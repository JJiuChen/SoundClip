namespace SoundClip.Core.Audio;

/// <summary>Base class for audio problems that carry a message suitable for end users.</summary>
public class SoundClipAudioException : Exception
{
    public SoundClipAudioException(string message) : base(message) { }
    public SoundClipAudioException(string message, Exception inner) : base(message, inner) { }
}

public sealed class NoAudioDeviceException : SoundClipAudioException
{
    public NoAudioDeviceException(string message) : base(message) { }
}

public sealed class DeviceNotAvailableException : SoundClipAudioException
{
    public DeviceNotAvailableException(string message) : base(message) { }
}

public sealed class VirtualCableNotReadyException : SoundClipAudioException
{
    public VirtualCableNotReadyException(string message) : base(message) { }
}

public sealed class AudioFileException : SoundClipAudioException
{
    public AudioFileException(string message, Exception? inner = null) : base(message, inner ?? new Exception(message)) { }
}

public sealed class InsufficientStorageException : SoundClipAudioException
{
    public InsufficientStorageException(string message) : base(message) { }
}

public sealed class RecordingException : SoundClipAudioException
{
    public RecordingException(string message, Exception? inner = null) : base(message, inner ?? new Exception(message)) { }
}
