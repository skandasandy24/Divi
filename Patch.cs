using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Divi;

/// <summary>
/// The difference between two versions of Divi.exe. Most of that file is .NET and stays the same, so a patch only
/// says which pieces of the old file to take and brings the new ones along.
/// </summary>
internal static class Patch
{
    private const string Mark = "DiviPatch1";

    /// <summary>Makes the new file from the old one. The caller compares its checksum with the one it expects.</summary>
    /// <param name="size">How big the result has to be. Nothing longer is ever written.</param>
    /// <returns>The checksum of what was made.</returns>
    public static string Apply(string old, string patch, string result, long size)
    {
        using var from = new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var parts = new BinaryReader(new BrotliStream(File.OpenRead(patch), CompressionMode.Decompress));
        using var to = new FileStream(result, FileMode.CreateNew, FileAccess.Write);
        using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            if (parts.ReadString() != Mark) throw new InvalidDataException("not a patch");
            var piece = new byte[128 * 1024];
            long total = 0;
            while (parts.ReadByte() is var kind && kind != 0)
            {
                if (kind > 2) throw new InvalidDataException("unknown part");
                if (kind == 1)
                {
                    long at = parts.ReadInt64();
                    if (at < 0 || at > from.Length) throw new InvalidDataException("outside the old file");
                    from.Position = at;
                }
                long left = parts.ReadInt64();
                if (left <= 0 || left > size - total) throw new InvalidDataException("longer than announced");
                total += left;
                while (left > 0)
                {
                    int read = (kind == 1 ? from : parts.BaseStream).Read(piece, 0, (int)Math.Min(piece.Length, left));
                    if (read == 0) throw new InvalidDataException("ends too early");
                    sum.AppendData(piece, 0, read);
                    to.Write(piece, 0, read);
                    left -= read;
                }
            }
            if (total != size) throw new InvalidDataException("shorter than announced");
        }
        catch (Exception e) when (e is EndOfStreamException or FormatException or InvalidOperationException) { throw new InvalidDataException("damaged patch", e); }
        return Convert.ToHexStringLower(sum.GetHashAndReset());
    }

    public static string Checksum(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1 << 20);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

#if DEBUG
    private const int Window = 32, Step = 16;

    /// <summary>Finds every longer piece of the new file in the old one. Only for making releases.</summary>
    public static void Make(string old, string fresh, string patch)
    {
        byte[] a = File.ReadAllBytes(old), b = File.ReadAllBytes(fresh);
        const ulong prime = 1099511628211;
        ulong top = 1;
        for (int i = 1; i < Window; i++) top *= prime;
        ulong Hash(byte[] of, int at) { ulong h = 0; for (int i = 0; i < Window; i++) h = h * prime + of[at + i] + 1; return h; }

        var places = new Dictionary<ulong, int>(a.Length / Step + 1);
        for (int i = 0; i + Window <= a.Length; i += Step) places.TryAdd(Hash(a, i), i);

        using var to = new BinaryWriter(new BrotliStream(File.Create(patch), CompressionLevel.SmallestSize));
        to.Write(Mark);
        int at = 0, written = 0;
        ulong hash = b.Length >= Window ? Hash(b, 0) : 0;
        while (at + Window <= b.Length)
        {
            if (places.TryGetValue(hash, out int place) && a.AsSpan(place, Window).SequenceEqual(b.AsSpan(at, Window)))
            {
                int start = at, from = place, end = at + Window, last = place + Window;
                while (start > written && from > 0 && a[from - 1] == b[start - 1]) { start--; from--; }
                while (end < b.Length && last < a.Length && a[last] == b[end]) { end++; last++; }
                New(written, start);
                to.Write((byte)1);
                to.Write((long)from);
                to.Write((long)(end - start));
                at = written = end;
                if (at + Window <= b.Length) hash = Hash(b, at);
                continue;
            }
            if (at + Window < b.Length) hash = (hash - (ulong)(b[at] + 1) * top) * prime + b[at + Window] + 1;
            at++;
        }
        New(written, b.Length);
        to.Write((byte)0);

        void New(int start, int end)
        {
            if (end <= start) return;
            to.Write((byte)2);
            to.Write((long)(end - start));
            to.Write(b, start, end - start);
        }
    }

    /// <summary>
    /// What a release needs beside its ZIP: --release-files new.zip folder [old.zip …] writes Divi-x.y.z.json and a patch from
    /// every older one, and makes the new version from each patch once to be sure.
    /// </summary>
    public static int Release(string zip, string folder, string[] olds)
    {
        Directory.CreateDirectory(folder);
        string work = Path.Combine(folder, "work-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string Program(string archive, string name)
            {
                using var open = ZipFile.OpenRead(archive);
                string place = Path.Combine(work, name);
                open.Entries.First(e => e.FullName.Split('/', '\\')[^1] == "Divi.exe").ExtractToFile(place);
                return place;
            }
            string fresh = Program(zip, "new.exe"), program = Checksum(fresh);
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(fresh);
            string number = $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}";
            long size = new FileInfo(fresh).Length;
            var texts = new Dictionary<string, string>();
            using (var open = ZipFile.OpenRead(zip))
                foreach (var text in open.Entries.Where(e => e.FullName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
                {
                    using var bytes = new MemoryStream();
                    using (var stream = text.Open()) stream.CopyTo(bytes);
                    texts[text.FullName.Split('/', '\\')[^1]] = Convert.ToBase64String(bytes.ToArray());
                }

            var patches = new List<PatchInfo>();
            foreach (string old in olds)
            {
                string before = Program(old, $"old{patches.Count}-{Guid.NewGuid():N}.exe"), known = Checksum(before);
                if (known == program || patches.Any(p => p.From == known)) continue;
                string name = $"Divi-{number}-from-{known[..12]}.patch", place = Path.Combine(folder, name), made = Path.Combine(work, Guid.NewGuid().ToString("N"));
                Make(before, fresh, place);
                if (Apply(before, place, made, size) != program) throw new InvalidDataException($"{name} makes something else");
                File.Delete(made);
                long length = new FileInfo(place).Length;
                Console.WriteLine($"{name}: {length / 1000} KB instead of {new FileInfo(zip).Length / 1000} KB");
                if (length > new FileInfo(zip).Length / 2) { File.Delete(place); continue; } // Not worth it.
                patches.Add(new(known, name, length, Checksum(place)));
            }
            string manifest = Path.Combine(folder, $"Divi-{number}.json");
            File.WriteAllText(manifest, System.Text.Json.JsonSerializer.Serialize(new UpdateParts(Checksum(zip), program, size, patches, texts)));
            Console.WriteLine($"Divi-{number}.json: program {program}, {patches.Count} patches");
            return 0;
        }
        catch (Exception e) { Console.WriteLine(e); return 1; }
        finally { Directory.Delete(work, true); }
    }
#endif
}

/// <summary>What lies beside a release's ZIP, from Divi-x.y.z.json.</summary>
/// <param name="Zip">The ZIP this was written for. If that was replaced since, none of it counts.</param>
/// <param name="Program">The checksum of its Divi.exe.</param>
/// <param name="Texts">The texts beside Divi.exe, in Base64.</param>
internal sealed record UpdateParts(string Zip, string Program, long Size, List<PatchInfo> Patches, Dictionary<string, string> Texts);

/// <param name="From">The checksum of the Divi.exe it starts from.</param>
internal sealed record PatchInfo(string From, string Name, long Size, string Sha256);
