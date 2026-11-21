namespace VirtualFTP.Core;

public readonly record struct VirtualPath
{
    public static readonly VirtualPath Root = new("/");

    public string Value { get; }

    public VirtualPath(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Value = "/";
            return;
        }

        string normalized = value.Replace('\\', '/');
        if (!normalized.StartsWith('/'))
        {
            normalized = "/" + normalized;
        }

        if (normalized.Length > 1 && normalized.EndsWith('/'))
        {
            normalized = normalized.TrimEnd('/');
        }

        Value = normalized;
    }

    public bool IsRoot => Value == "/";

    public string FileName
    {
        get
        {
            if (IsRoot)
            {
                return string.Empty;
            }

            int idx = Value.LastIndexOf('/');
            return idx >= 0 ? Value[(idx + 1)..] : Value;
        }
    }

    public VirtualPath Parent
    {
        get
        {
            if (IsRoot)
            {
                return Root;
            }

            int idx = Value.LastIndexOf('/');
            return idx <= 0 ? Root : new VirtualPath(Value[..idx]);
        }
    }

    public IReadOnlyList<string> GetAncestorPaths()
    {
        if (IsRoot)
        {
            return ["/"];
        }

        var ancestors = new List<string> { "/" };
        int index = 1;
        while (index < Value.Length)
        {
            int nextSlash = Value.IndexOf('/', index);
            if (nextSlash < 0)
            {
                ancestors.Add(Value);
                break;
            }

            ancestors.Add(Value[..nextSlash]);
            index = nextSlash + 1;
        }

        return ancestors;
    }

    public override string ToString() => Value;
}
