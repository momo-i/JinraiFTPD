namespace VirtualFTP.Management.Api.Validation;

public static class InputSanitizer
{
    public static bool ContainsControlCharacters(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        foreach (char c in value)
        {
            if (c <= 0x1F || c == 0x7F)
            {
                return true;
            }
        }

        return false;
    }

    public static string TrimText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

    public static bool IsValidVirtualPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string trimmed = value.Trim();
        if (ContainsControlCharacters(trimmed) || !trimmed.StartsWith('/'))
        {
            return false;
        }

        if (trimmed.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        foreach (string segment in trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment is "." or "..")
            {
                return false;
            }
        }

        return true;
    }
}

