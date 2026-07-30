namespace ChiptunePlayer.Companion.Core;

public sealed class RomSnapshot
{
    public RomSnapshot(RomInspectionResult inspection, byte[] bytes)
    {
        if (!inspection.IsCompatible)
            throw new ArgumentException("A published ROM must be compatible.", nameof(inspection));
        Inspection = inspection;
        Bytes = bytes.ToArray();
    }

    public RomInspectionResult Inspection { get; }
    internal byte[] Bytes { get; }
}
