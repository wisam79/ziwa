namespace Ziwa.Infrastructure.Export;

/// <summary>Numbered files are not covered by the save picker's overwrite confirmation.</summary>
internal sealed class RasterExportBatch
{
    private readonly (string Target, string Staged)[] _files;
    private int _published;

    public RasterExportBatch(string pattern, IReadOnlyList<int> pages, bool asJpeg)
    {
        string directory = Path.GetDirectoryName(pattern) ?? string.Empty;
        string stem = Path.GetFileNameWithoutExtension(pattern);
        string extension = Path.GetExtension(pattern);
        if (extension.Length == 0) { extension = asJpeg ? ".jpg" : ".png"; }
        _files = new (string, string)[pages.Count];
        for (int i = 0; i < pages.Count; i++)
        {
            string target = Path.Combine(directory, $"{stem}-p{pages[i] + 1}{extension}");
            if (Path.Exists(target)) { throw Conflict(target); }
            _files[i] = (target, Path.Combine(directory, $".ziwa-{Guid.NewGuid():N}.tmp"));
        }
    }

    public (string Target, string Staged) this[int index] => _files[index];

    public void Publish(CancellationToken token)
    {
        foreach (var (target, staged) in _files)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                File.Move(staged, target, overwrite: false);
            }
            catch (IOException) when (Path.Exists(target))
            {
                throw Conflict(target);
            }
            _published++;
        }
    }

    public void RollBack(Exception cause)
    {
        string? leftover = null;
        for (int i = 0; i < _files.Length; i++)
        {
            // Never delete the destination of a failed move: it may belong to another export.
            string path = i < _published ? _files[i].Target : _files[i].Staged;
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                leftover ??= path;
            }
        }

        if (leftover is not null)
        {
            throw new IOException($"لم يكتمل التصدير وتعذّر تنظيف بعض الملفات، منها: {leftover}", cause);
        }
    }

    private static IOException Conflict(string target) =>
        new($"الملف {Path.GetFileName(target)} موجود بالفعل. اختر اسمًا آخر لتصدير الصفحات.");
}
