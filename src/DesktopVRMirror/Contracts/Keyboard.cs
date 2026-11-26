using System.Numerics;

namespace DesktopVRMirror.Contracts;

public enum KeyboardAutoShow { Always, AfterVrClick, Never }

// Window: active window; VrcChatbox: VRChat OSC chatbox
public enum KeyboardOutput { Window, VrcChatbox }

// dictation language, Auto detects per phrase
public enum VoiceLanguage { Auto, Ru, En }

// formats and languages are frontend data (ids are file ids)
public sealed record KeyboardSettings(
    string FormatId,
    IReadOnlyList<string> Languages,
    string Language,
    bool SyncWindowsLayout,
    KeyboardAutoShow AutoShow,
    float WidthMeters,
    bool Haptics,
    bool Sound)
{
    // texture height / width, set by the frontend per format
    public float AspectHW { get; init; } = 0.33f;

    // false: every show places it in front of the user
    public bool RememberPosition { get; init; } = true;

    // set once the user moved it
    public bool PositionSaved { get; init; }

    // hide when focus leaves the text field
    public bool AutoHide { get; init; } = true;

    // face the HMD while dragged
    public bool FaceUser { get; init; } = true;
    public Vector3 Position { get; init; } = new(0, 1.0f, -0.6f);
    public Vector3 RotationDeg { get; init; } = new(-30f, 0, 0);
    public float Alpha { get; init; } = 1f;

    public KeyboardOutput Output { get; init; } = KeyboardOutput.Window;

    // chatbox notification sound
    public bool ChatboxSound { get; init; } = true;

    public VoiceLanguage VoiceLanguage { get; init; } = VoiceLanguage.Auto;

    // user formats included, file id
    public string? CustomFormatId { get; init; }

    public static readonly KeyboardSettings Default = new("75", new[] { "en", "ru" }, "en", true, KeyboardAutoShow.AfterVrClick, 0.9f, true, false);
}

public sealed record KeyboardStatus(
    bool Visible,
    // window that receives typing, null: none
    string? TargetTitle,
    // focused element is a text field (UI Automation)
    bool FocusIsEdit,
    // foreground is a VR game, typing would go into it
    bool TargetIsGame)
{
    // chatbox mode: text not sent yet (Enter sends, Escape clears)
    public string ChatboxDraft { get; init; } = "";
    public const int ChatboxMax = 144;

    // OSC send failed
    public string? ChatboxError { get; init; }

    // Windows Caps Lock toggle
    public bool CapsLock { get; init; }

    public VoiceState Voice { get; init; }
    // mic level or download progress
    public float VoiceLevel { get; init; }
    public string? VoiceMessage { get; init; }
    // last dictation can be removed
    public bool CanUndoVoice { get; init; }

    public static readonly KeyboardStatus Hidden = new(false, null, false, false);
}

public enum TextMode { Unicode, Scancode }

public enum VoiceState { Idle, Downloading, Listening, Transcribing }
