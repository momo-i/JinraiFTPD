namespace VirtualFTP.Core;

public static class TempFileNaming
{
    public const string Prefix = ".vftp.part.";
    public const string Suffix = ".tmp";

    public static string CreateTempFileName(string transferId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transferId);
        return string.Concat(Prefix, transferId, Suffix);
    }

    public static bool IsTempFileName(ReadOnlySpan<char> fileName)
    {
        return fileName.Length > Prefix.Length + Suffix.Length
            && fileName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase);
    }
}

