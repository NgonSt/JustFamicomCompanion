namespace ChiptunePlayer.Companion.Core;

public sealed class RomSnapshotStore
{
    private RomSnapshot? _current;

    public RomSnapshot? Current => Volatile.Read(ref _current);

    public void Publish(RomInspectionResult inspection, byte[] bytes)
    {
        Interlocked.Exchange(ref _current, new RomSnapshot(inspection, bytes));
    }

    public void Clear()
    {
        Interlocked.Exchange(ref _current, null);
    }
}
