using System.Security.Cryptography;

namespace ChiptunePlayer.Companion.Core;

public static class RomInspector
{
    public const int MaxRomBytes = 2_097_152;

    public static async Task<(RomInspectionResult Inspection, byte[]? Bytes)>
        ReadAndInspectAsync(string path, CancellationToken cancellationToken = default)
    {
        string fileName = Path.GetFileName(path);
        FileInfo file = new(path);
        if (!file.Exists)
            return (Failure(fileName, 0, "The selected file no longer exists."), null);
        if (file.Length > MaxRomBytes)
            return (
                Failure(
                    fileName,
                    file.Length > int.MaxValue ? int.MaxValue : (int)file.Length,
                    "ROM is larger than 2 MiB."),
                null);

        byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        RomInspectionResult inspection = Inspect(bytes, fileName);
        return (inspection, inspection.IsCompatible ? bytes : null);
    }

    public static RomInspectionResult Inspect(byte[]? data, string fileName)
    {
        int length = data?.Length ?? 0;
        if (data is null || length < 16)
            return Failure(fileName, length, "Invalid iNES header.");
        if (length > MaxRomBytes)
            return Failure(fileName, length, "ROM is larger than 2 MiB.");
        if (data[0] != 0x4e || data[1] != 0x45
            || data[2] != 0x53 || data[3] != 0x1a)
            return Failure(fileName, length, "Invalid iNES header.");

        int flags6 = data[6];
        int flags7 = data[7];

        int prgBanks = data[4];
        int chrBanks = data[5];
        int mapper = (flags6 >> 4) | (flags7 & 0xf0);
        bool hasTrainer = (flags6 & 0x04) != 0;
        bool hasBattery = (flags6 & 0x02) != 0;

        // Mirrors NesCart.LoadBytes: NES 2.0 adds mapper bits 8-11, the
        // submapper and PRG/CHR size MSBs. Other NES 2.0 fields are ignored.
        if ((flags7 & 0x0c) == 0x08)
        {
            mapper |= (data[8] & 0x0f) << 8;
            int submapper = data[8] >> 4;
            int prgMsb = data[9] & 0x0f;
            int chrMsb = data[9] >> 4;
            if (prgMsb == 0x0f || chrMsb == 0x0f)
                return Failure(fileName, length, "Unsupported NES 2.0 header.");
            prgBanks |= prgMsb << 8;
            chrBanks |= chrMsb << 8;
            if (mapper == 4 && submapper == 1)
                return Failure(
                    fileName, length, "MMC6 is not supported.",
                    mapper, prgBanks, chrBanks, hasTrainer, hasBattery);
        }

        if (mapper is < 0 or > 4)
            return Failure(
                fileName, length, $"Mapper {mapper} is not supported.",
                mapper, prgBanks, chrBanks, hasTrainer, hasBattery);

        bool invalidMapperSize =
            prgBanks < 1
            || (mapper == 0 && (prgBanks > 2 || chrBanks > 1))
            || (mapper == 2 && (prgBanks < 2 || chrBanks != 0))
            || (mapper == 3 && (prgBanks > 2 || chrBanks < 1));
        if (invalidMapperSize)
            return Failure(
                fileName, length, "PRG/CHR size is not supported.",
                mapper, prgBanks, chrBanks, hasTrainer, hasBattery);

        int payloadOffset = 16 + (hasTrainer ? 512 : 0);
        long requiredLength =
            (long)payloadOffset + (long)prgBanks * 16_384 + (long)chrBanks * 8_192;
        if (requiredLength > length)
            return Failure(
                fileName, length, "ROM data is shorter than its iNES header declares.",
                mapper, prgBanks, chrBanks, hasTrainer, hasBattery);

        string sha256 = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        return new RomInspectionResult(
            true,
            "",
            fileName,
            length,
            mapper,
            prgBanks,
            chrBanks,
            hasTrainer,
            hasBattery,
            sha256);
    }

    private static RomInspectionResult Failure(
        string fileName,
        int byteLength,
        string error,
        int mapper = 0,
        int prgBanks = 0,
        int chrBanks = 0,
        bool hasTrainer = false,
        bool hasBattery = false)
    {
        return new RomInspectionResult(
            false,
            error,
            fileName,
            byteLength,
            mapper,
            prgBanks,
            chrBanks,
            hasTrainer,
            hasBattery,
            "");
    }
}
