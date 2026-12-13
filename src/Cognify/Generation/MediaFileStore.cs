using System.Text.RegularExpressions;
using Cognify.Imaging;

namespace Cognify.Generation;

/// <summary>One file in the media store.</summary>
/// <param name="Name">File name without the directory.</param>
/// <param name="Path">Full path.</param>
/// <param name="SizeBytes">Size on disk.</param>
/// <param name="ModifiedUtc">Last write time.</param>
public sealed record MediaFileInfo(string Name, string Path, long SizeBytes, DateTime ModifiedUtc);

/// <summary>
/// The mind's gallery on disk: saves media artifacts under a media
/// directory (default <c>cognify_media</c>) with human-friendly names
/// (<c>image-0007-sunset.png</c>), and lists what is there so she can talk
/// about her own creations. Numbering continues from what is already on
/// disk, so restarting the mind never overwrites an earlier creation.
/// </summary>
public sealed class MediaFileStore
{
    private static readonly Regex NumberedName = new(@"^(.+)-(\d{4,})(\.[^.]*)?$", RegexOptions.Compiled);

    private readonly string _directory;
    private readonly object _gate = new();
    private int _counter;

    /// <summary>Creates a store rooted at the given directory.</summary>
    public MediaFileStore(string directory)
    {
        _directory = string.IsNullOrWhiteSpace(directory) ? "cognify_media" : directory;
        _counter = HighestExistingNumber();
    }

    /// <summary>The root directory of the store.</summary>
    public string Directory => _directory;

    /// <summary>The next number a saved file will receive.</summary>
    public int NextNumber { get { lock (_gate) return _counter + 1; } }

    /// <summary>Saves artifact bytes with the right extension; returns the full path.</summary>
    public string Save(string kind, string extension, byte[] data)
    {
        if (data is null || data.Length == 0)
            throw new ArgumentException("no bytes to save", nameof(data));
        var safeKind = new string((kind ?? "media").Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_').ToArray());
        if (safeKind.Length == 0) safeKind = "media";
        extension = string.IsNullOrWhiteSpace(extension) ? ".bin"
            : extension.StartsWith('.') ? extension : "." + extension;
        lock (_gate)
        {
            _counter++;
            System.IO.Directory.CreateDirectory(_directory);
            var fileName = $"{safeKind}-{_counter:D4}{extension}";
            var path = Path.Combine(_directory, fileName);
            File.WriteAllBytes(path, data);
            return path;
        }
    }

    /// <summary>Writes an image buffer in the given format.</summary>
    public string SaveImage(string kind, PixelBuffer image, ImageFormat format) =>
        Save(kind, ImageIO.ExtensionOf(format), ImageIO.Encode(image, format));

    /// <summary>Lists saved media files (name + size), newest first.</summary>
    public IReadOnlyList<string> ListFiles() =>
        List().Select(f => $"{f.Name} ({f.SizeBytes / 1024.0:0} KB)").ToList();

    /// <summary>Lists saved media files with full details, newest first.</summary>
    public IReadOnlyList<MediaFileInfo> List()
    {
        if (!System.IO.Directory.Exists(_directory)) return [];
        return System.IO.Directory.EnumerateFiles(_directory)
            .Select(f =>
            {
                var info = new FileInfo(f);
                return new MediaFileInfo(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc);
            })
            .OrderByDescending(f => f.ModifiedUtc)
            .ThenByDescending(f => Number(f.Name))
            .ThenByDescending(f => f.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Bytes used by the files in the store.</summary>
    public long TotalBytes() => List().Sum(f => f.SizeBytes);

    /// <summary>Resolves a file name (or a path inside the store) to its full path.</summary>
    /// <exception cref="FileNotFoundException">The name does not exist or points outside the store.</exception>
    public string Resolve(string nameOrPath)
    {
        if (string.IsNullOrWhiteSpace(nameOrPath))
            throw new FileNotFoundException("no media file name given");
        string root = Path.GetFullPath(_directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string candidate = Path.IsPathRooted(nameOrPath)
            ? Path.GetFullPath(nameOrPath)
            : Path.GetFullPath(Path.Combine(root, nameOrPath));
        if (!IsInside(root, candidate))
            throw new FileNotFoundException($"media file '{nameOrPath}' is outside the store '{root}'");
        if (File.Exists(candidate)) return candidate;
        throw new FileNotFoundException($"no media file named '{nameOrPath}' in '{root}'");
    }

    private static bool IsInside(string root, string candidate)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return candidate.Length > root.Length
               && candidate.StartsWith(root + Path.DirectorySeparatorChar, comparison);
    }

    private int HighestExistingNumber()
    {
        if (!System.IO.Directory.Exists(_directory)) return 0;
        int highest = 0;
        foreach (var file in System.IO.Directory.EnumerateFiles(_directory))
        {
            int number = Number(Path.GetFileName(file));
            if (number > highest) highest = number;
        }
        return highest;
    }

    private static int Number(string name)
    {
        var match = NumberedName.Match(name);
        return match.Success && int.TryParse(match.Groups[2].Value, out int number) ? number : -1;
    }
}
