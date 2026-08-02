using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiNotification;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using ThoseDamnBartenders.Models;

namespace ThoseDamnBartenders.Services;

/// <summary>
/// Gets a composed line of text to the game, by whichever route the user has chosen.
///
/// Clipboard is the default and always safe. Direct sending writes into the chat box and is
/// gated behind an explicit acknowledgement, because automating chat input is against the
/// game's terms of service.
/// </summary>
public sealed class ChatSender
{
    /// <summary>The game rejects chat entries longer than this many UTF-8 bytes.</summary>
    public const int MaxMessageBytes = ChatText.MaxMessageBytes;

    /// <summary>
    /// The only slash commands direct-send will ever emit. Anything else — including anything
    /// that arrives from a macro body — is refused. This plugin sends chat, it does not
    /// execute game commands.
    /// </summary>
    private static readonly string[] AllowedPrefixes =
    {
        "/say", "/s", "/em", "/e", "/yell", "/y", "/shout", "/sh",
        "/party", "/p", "/alliance", "/a", "/freecompany", "/fc",
        "/echo", "/tell", "/t", "/cwl1", "/cwl2", "/cwl3", "/cwl4",
        "/cwl5", "/cwl6", "/cwl7", "/cwl8", "/linkshell1", "/l1", "/l2",
        "/l3", "/l4", "/l5", "/l6", "/l7", "/l8",
    };

    private long lastSentTick;

    private static Configuration Config => Plugin.Config;

    /// <summary>True when direct sending has been acknowledged in Settings.</summary>
    public bool AutoSendArmed => Config.AcknowledgedAutoSendRisk;

    /// <summary>
    /// Composes <paramref name="prefix"/> and <paramref name="body"/> into a chat line and
    /// delivers it. Returns false when the line was rejected, with the reason in
    /// <paramref name="error"/>.
    /// </summary>
    public bool Send(string prefix, string body, DeliveryMode mode, out string error)
    {
        error = string.Empty;

        var line = Compose(prefix, body);
        if (line.Length == 0)
        {
            error = "Nothing to send.";
            return false;
        }

        if (!Validate(line, out error))
            return false;

        var resolved = Resolve(mode);

        return resolved == DeliveryMode.Auto
            ? SendDirect(line, out error)
            : SendViaClipboard(line);
    }

    public bool Send(string prefix, string body, DeliveryMode mode) => Send(prefix, body, mode, out _);

    // ------------------------------------------------------------------ composition

    /// <summary>
    /// Builds the final line. Global dry run collapses every channel to /echo, so a rehearsal
    /// cannot leak into public chat no matter which channel a macro specifies.
    /// </summary>
    public static string Compose(string prefix, string body)
    {
        body = Sanitise(body);
        if (body.Length == 0) return string.Empty;

        if (Config.GlobalDryRun)
            return $"/echo {body}";

        prefix = prefix.Trim();
        if (prefix.Length == 0)
            return body.StartsWith('/') ? body : $"/say {body}";

        return $"{prefix} {body}";
    }

    /// <inheritdoc cref="ChatText.Sanitise"/>
    public static string Sanitise(string text) => ChatText.Sanitise(text);

    /// <inheritdoc cref="ChatText.WrapBody"/>
    public static List<string> WrapBody(string prefix, string body) => ChatText.WrapBody(prefix, body);

    private static DeliveryMode Resolve(DeliveryMode mode)
    {
        var resolved = mode == DeliveryMode.Inherit ? Config.DefaultDeliveryMode : mode;

        // Direct sending is never used unless the user has explicitly acknowledged it,
        // regardless of what any individual announcement or macro asks for.
        if (resolved == DeliveryMode.Auto && !Config.AcknowledgedAutoSendRisk)
            resolved = DeliveryMode.Clipboard;

        return resolved;
    }

    private static bool Validate(string line, out string error)
    {
        error = string.Empty;

        var bytes = Encoding.UTF8.GetByteCount(line);
        if (bytes > MaxMessageBytes)
        {
            error = Config.WrapLongLines
                ? $"Line is {bytes} bytes even after wrapping; the game's limit is {MaxMessageBytes}."
                : $"Line is {bytes} bytes; the game's limit is {MaxMessageBytes}. Turn on line wrapping in Settings.";
            return false;
        }

        if (!line.StartsWith('/'))
            return true;

        var command = line.Split(' ', 2)[0].ToLowerInvariant();
        if (AllowedPrefixes.Contains(command)) return true;

        error = $"\"{command}\" is not a chat channel, so Those Damn Bartenders will not send it.";
        return false;
    }

    // ------------------------------------------------------------------ delivery

    private bool SendViaClipboard(string line)
    {
        ImGui.SetClipboardText(line);

        Svc.Notifications.AddNotification(new Notification
        {
            Title = "Those Damn Bartenders — copied, press Ctrl+V",
            Content = line,
            Type = NotificationType.Info,
            InitialDuration = TimeSpan.FromSeconds(6),
        });

        if (Config.ClipboardEchoToChat)
            Svc.Chat.Print($"[TDB] Staged: {line}");

        if (Config.ClipboardSound)
            PlaySound();

        return true;
    }

    private unsafe bool SendDirect(string line, out string error)
    {
        error = string.Empty;

        var now = Environment.TickCount64;
        if (now - lastSentTick < Config.MinSendIntervalMs)
        {
            error = "Throttled: too soon after the previous line.";
            return false;
        }

        if (!Svc.ClientState.IsLoggedIn)
        {
            error = "Not logged in.";
            return false;
        }

        try
        {
            var uiModule = UIModule.Instance();
            if (uiModule == null)
            {
                error = "UIModule was unavailable.";
                return false;
            }

            var payload = Utf8String.FromString(line);
            if (payload == null)
            {
                error = "Could not allocate the message.";
                return false;
            }

            try
            {
                uiModule->ProcessChatBoxEntry(payload);
            }
            finally
            {
                payload->Dtor(true);
            }

            lastSentTick = now;
            return true;
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "TDB: direct chat send failed.");
            error = "Direct send failed; see the log.";
            return false;
        }
    }

    private static void PlaySound()
    {
        try
        {
            UIGlobals.PlayChatSoundEffect(1);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "TDB: could not play the notification sound.");
        }
    }
}
