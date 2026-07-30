namespace ChiptunePlayer.Companion.Core;

public sealed record RomInspectionResult(
    bool IsCompatible,
    string Error,
    string FileName,
    int ByteLength,
    int Mapper,
    int PrgBanks,
    int ChrBanks,
    bool HasTrainer,
    bool HasBattery,
    string Sha256)
{
    public int PrgKiB => PrgBanks * 16;
    public int ChrKiB => ChrBanks * 8;
}
