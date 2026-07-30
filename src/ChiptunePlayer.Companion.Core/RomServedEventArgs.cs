namespace ChiptunePlayer.Companion.Core;

public sealed class RomServedEventArgs : EventArgs
{
    public RomServedEventArgs(string fileName, int byteLength, DateTimeOffset servedAt)
    {
        FileName = fileName;
        ByteLength = byteLength;
        ServedAt = servedAt;
    }

    public string FileName { get; }
    public int ByteLength { get; }
    public DateTimeOffset ServedAt { get; }
}
