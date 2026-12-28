using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Ziwa.Application.Persistence;

namespace Ziwa.Infrastructure.Persistence;

public sealed partial class SqliteProjectRepo
{
    public async Task ExportBackupAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string destination = Path.GetFullPath(path);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? staging = null;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            IReadOnlyList<ProjectLibraryEntry> projects = await ListCoreAsync(connection, cancellationToken).ConfigureAwait(false);
            if (projects.Count > PersistenceFiles.MaxBackupProjects)
            {
                throw new InvalidDataException("The library exceeds the backup project limit.");
            }

            if (destination.Equals(_databasePath, PersistenceFiles.PathComparison)
                || destination.Equals(_databasePath + "-wal", PersistenceFiles.PathComparison)
                || destination.Equals(_databasePath + "-shm", PersistenceFiles.PathComparison)
                || projects.Any(entry => destination.Equals(entry.Path, PersistenceFiles.PathComparison)))
            {
                throw new InvalidDataException("A backup cannot replace a project or the library database.");
            }

            staging = Path.Combine(_root, ".backup-" + Guid.NewGuid().ToString("N"));
            PersistenceFiles.EnsureRegularDirectory(staging);
            await _atomicWriter.WriteAtomicallyAsync(destination, async (output, token) =>
            {
                var manifestProjects = new List<BackupProject>();
                long totalBytes = 0;
                using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                {
                    for (int index = 0; index < projects.Count; index++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        ProjectLibraryEntry entry = projects[index];
                        byte[] bytes = await PersistenceFiles.ReadBoundedAsync(entry.Path, PersistenceFiles.MaxProjectBytes, cancellationToken).ConfigureAwait(false);
                        totalBytes += bytes.Length;
                        if (totalBytes > PersistenceFiles.MaxBackupBytes)
                        {
                            throw new InvalidDataException("The backup exceeds the total project size limit.");
                        }

                        string fileName = index.ToString("D6", CultureInfo.InvariantCulture) + ".ziwa";
                        string stagedPath = Path.Combine(staging, fileName);
                        await _atomicWriter.WriteBytesAtomicallyAsync(stagedPath, bytes, cancellationToken).ConfigureAwait(false);
                        ProjectSnapshot snapshot = await _projectStore.LoadAsync(stagedPath, cancellationToken).ConfigureAwait(false);
                        if (snapshot.Document.Id != entry.DocumentId)
                        {
                            throw new InvalidDataException("A library project no longer matches its recorded document id.");
                        }

                        string archivePath = "projects/" + fileName;
                        await using (Stream target = archive.CreateEntry(archivePath, CompressionLevel.Optimal).Open())
                        {
                            await target.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                        }

                        manifestProjects.Add(new BackupProject(archivePath, entry, Convert.ToHexString(SHA256.HashData(bytes))));
                        File.Delete(stagedPath);
                    }

                    byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new BackupManifest(1, manifestProjects), PersistenceFiles.JsonOptions);
                    if (manifest.Length > PersistenceFiles.MaxManifestBytes)
                    {
                        throw new InvalidDataException("The backup manifest exceeds its size limit.");
                    }

                    await using Stream targetManifest = archive.CreateEntry("manifest.json", CompressionLevel.Optimal).Open();
                    await targetManifest.WriteAsync(manifest, cancellationToken).ConfigureAwait(false);
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (staging is not null) { PersistenceFiles.DeleteDirectoryBestEffort(staging); }
            _gate.Release();
        }
    }

    public async Task<int> ImportBackupAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? staging = null;
        string? importedDirectory = null;
        bool committed = false;
        bool published = false;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            string source = Path.GetFullPath(path);
            PersistenceFiles.EnsureRegularFile(source);
            await using var sourceStream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (sourceStream.Length > PersistenceFiles.MaxBackupBytes)
            {
                throw new InvalidDataException("The archive exceeds its size limit.");
            }

            using var archive = new ZipArchive(sourceStream, ZipArchiveMode.Read, leaveOpen: true);
            Dictionary<string, ZipArchiveEntry> entries = ValidateArchiveEntries(archive);
            if (!entries.TryGetValue("manifest.json", out ZipArchiveEntry? manifestEntry) || manifestEntry.Length > PersistenceFiles.MaxManifestBytes)
            {
                throw new InvalidDataException("Missing or oversized backup manifest.");
            }

            BackupManifest manifest;
            await using (Stream stream = manifestEntry.Open())
            {
                byte[] bytes = await PersistenceFiles.ReadBoundedAsync(stream, PersistenceFiles.MaxManifestBytes, cancellationToken).ConfigureAwait(false);
                ProjectDocumentSerializer.ValidateUniqueProperties(bytes);
                try
                {
                    manifest = JsonSerializer.Deserialize<BackupManifest>(bytes, PersistenceFiles.JsonOptions)
                        ?? throw new InvalidDataException("Empty backup manifest.");
                }
                catch (JsonException exception)
                {
                    throw new InvalidDataException("Invalid backup manifest.", exception);
                }
            }

            ValidateManifest(manifest, entries);
            string importsRoot = Path.Combine(_root, "imports");
            PersistenceFiles.EnsureRegularDirectory(importsRoot);
            string importId = Guid.NewGuid().ToString("N");
            staging = Path.Combine(importsRoot, ".staging-" + importId);
            importedDirectory = Path.Combine(importsRoot, importId);
            PersistenceFiles.EnsureRegularDirectory(staging);
            var imported = new List<ProjectLibraryEntry>();
            foreach (BackupProject project in manifest.Projects)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ZipArchiveEntry zipEntry = entries[project.File];
                byte[] bytes;
                await using (Stream stream = zipEntry.Open())
                {
                    bytes = await PersistenceFiles.ReadBoundedAsync(stream, PersistenceFiles.MaxProjectBytes, cancellationToken).ConfigureAwait(false);
                }

                if (bytes.LongLength != zipEntry.Length || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(project.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Backup project checksum mismatch.");
                }

                string name = Path.GetFileName(project.File);
                string stagedPath = Path.Combine(staging, name);
                await _atomicWriter.WriteBytesAtomicallyAsync(stagedPath, bytes, cancellationToken).ConfigureAwait(false);
                ProjectSnapshot snapshot = await _projectStore.LoadAsync(stagedPath, cancellationToken).ConfigureAwait(false);
                if (snapshot.Document.Id != project.Metadata.DocumentId)
                {
                    throw new InvalidDataException("Backup project metadata does not match the bundle.");
                }

                imported.Add(project.Metadata with { Path = Path.Combine(importedDirectory, name) });
            }

            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(staging, importedDirectory);
            published = true;
            using SqliteTransaction transaction = connection.BeginTransaction();
            foreach (ProjectLibraryEntry entry in imported)
            {
                await RecordCoreAsync(connection, transaction, entry, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            committed = true;
            return imported.Count;
        }
        finally
        {
            if (staging is not null) { PersistenceFiles.DeleteDirectoryBestEffort(staging); }
            if (!committed && published && importedDirectory is not null) { PersistenceFiles.DeleteDirectoryBestEffort(importedDirectory); }
            _gate.Release();
        }
    }

    private static Dictionary<string, ZipArchiveEntry> ValidateArchiveEntries(ZipArchive archive)
    {
        if (archive.Entries.Count > PersistenceFiles.MaxBackupProjects + 1)
        {
            throw new InvalidDataException("The archive contains too many entries.");
        }

        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        var uniqueNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string name = entry.FullName;
            bool projectName = name.Length == 20 && name.StartsWith("projects/", StringComparison.Ordinal)
                && name.EndsWith(".ziwa", StringComparison.Ordinal)
                && name.AsSpan(9, 6).IndexOfAnyExceptInRange('0', '9') < 0;
            if ((name != "manifest.json" && !projectName) || !uniqueNames.Add(name) || entry.Length < 0)
            {
                throw new InvalidDataException("Unexpected, duplicate, or unsafe backup entry.");
            }

            entries.Add(name, entry);
        }

        return entries;
    }

    private static void ValidateManifest(BackupManifest manifest, Dictionary<string, ZipArchiveEntry> entries)
    {
        if (manifest.Version != 1 || manifest.Projects is null || manifest.Projects.Count > PersistenceFiles.MaxBackupProjects || entries.Count != manifest.Projects.Count + 1)
        {
            throw new InvalidDataException("Unsupported or inconsistent backup manifest.");
        }

        var used = new HashSet<string>(StringComparer.Ordinal);
        long totalBytes = 0;
        foreach (BackupProject project in manifest.Projects)
        {
            if (project is null || project.File is null || !project.File.StartsWith("projects/", StringComparison.Ordinal)
                || !used.Add(project.File) || !entries.TryGetValue(project.File, out ZipArchiveEntry? entry)
                || entry.Length > PersistenceFiles.MaxProjectBytes || project.Sha256 is null
                || project.Sha256.Length != 64 || !project.Sha256.All(Uri.IsHexDigit))
            {
                throw new InvalidDataException("Invalid backup project metadata.");
            }

            try { ValidateEntry(project.Metadata); }
            catch (ArgumentException exception) { throw new InvalidDataException("Invalid backup project path.", exception); }

            totalBytes += entry.Length;
            if (totalBytes > PersistenceFiles.MaxBackupBytes)
            {
                throw new InvalidDataException("The backup exceeds the total project size limit.");
            }
        }
    }

    private sealed record BackupManifest(int Version, List<BackupProject> Projects);
    private sealed record BackupProject(string File, ProjectLibraryEntry Metadata, string Sha256);
}
