using System.IO;

namespace Divi;

/// <summary>Where the files are that were dragged to the island. Only that: they are never opened, moved or deleted here.</summary>
internal sealed class Shelf
{
    private readonly List<string> _files = [];

    public IReadOnlyList<string> Files => _files;
    public int Count => _files.Count;
    public event Action? Changed;

    public static bool Exists(string file) => File.Exists(file) || Directory.Exists(file);

    public void Add(IEnumerable<string> files)
    {
        int before = _files.Count;
        foreach (string file in files) if (!_files.Contains(file, StringComparer.OrdinalIgnoreCase) && Exists(file)) _files.Add(file);
        if (_files.Count != before) Changed?.Invoke();
    }

    public void Remove(IEnumerable<string> files)
    {
        var gone = files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_files.RemoveAll(gone.Contains) > 0) Changed?.Invoke();
    }

    public void Clear() => Remove(_files.ToList());

    /// <summary>Lets go of what was renamed, moved or deleted meanwhile.</summary>
    public void Look() => Remove(_files.Where(f => !Exists(f)).ToList());
}
