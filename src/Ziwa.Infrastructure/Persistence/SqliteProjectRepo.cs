using System.Globalization;
using Microsoft.Data.Sqlite;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Primitives;

namespace Ziwa.Infrastructure.Persistence;

public sealed partial class SqliteProjectRepo : IProjectLibrary, IDisposable, IAsyncDisposable
{
    private const int SchemaVersion = 1;
    private readonly string _root;
    private readonly string _databasePath;
    private readonly IProjectStore _projectStore;
    private readonly IAtomicFileWriter _atomicWriter;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _initialized;
    private bool _disposed;

    public SqliteProjectRepo(ProjectStorageOptions options, IProjectStore projectStore, IAtomicFileWriter atomicWriter)
    {
        _root = PersistenceFiles.Root(options);
        _databasePath = Path.Combine(_root, "projects.db");
        _projectStore = projectStore ?? throw new ArgumentNullException(nameof(projectStore));
        _atomicWriter = atomicWriter ?? throw new ArgumentNullException(nameof(atomicWriter));
    }

    public async Task<IReadOnlyList<ProjectLibraryEntry>> ListAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            return await ListCoreAsync(connection, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RecordAsync(ProjectLibraryEntry entry, CancellationToken cancellationToken = default)
    {
        entry = ValidateEntry(entry);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await RecordCoreAsync(connection, null, entry, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = Path.GetFullPath(path);
        string key = OperatingSystem.IsWindows() ? fullPath.ToUpperInvariant() : fullPath;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Projects WHERE PathKey = $key;";
            command.Parameters.AddWithValue("$key", key);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        PersistenceFiles.EnsureRegularDirectory(_root);
        if (File.Exists(_databasePath)) { PersistenceFiles.EnsureRegularFile(_databasePath); }

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = 10,
        }.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            using (SqliteCommand pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
                await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!_initialized)
            {
                using SqliteTransaction transaction = connection.BeginTransaction();
                using SqliteCommand migration = connection.CreateCommand();
                migration.Transaction = transaction;
                migration.CommandText = "CREATE TABLE IF NOT EXISTS SchemaMigrations (Version INTEGER PRIMARY KEY, AppliedAtUtc TEXT NOT NULL);";
                await migration.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                migration.CommandText = "SELECT COALESCE(MAX(Version), 0) FROM SchemaMigrations;";
                int version = Convert.ToInt32(await migration.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
                if (version > SchemaVersion)
                {
                    throw new InvalidDataException("The project library schema is newer than this application.");
                }

                if (version < 1)
                {
                    migration.CommandText = """
                        CREATE TABLE Projects (
                            PathKey TEXT PRIMARY KEY NOT NULL,
                            Path TEXT NOT NULL,
                            DocumentId TEXT NOT NULL,
                            Title TEXT NOT NULL,
                            SavedAtUtc TEXT NOT NULL,
                            OpenedAtUtc TEXT NOT NULL
                        );
                        CREATE INDEX IX_Projects_OpenedAtUtc ON Projects (OpenedAtUtc DESC);
                        INSERT INTO SchemaMigrations (Version, AppliedAtUtc) VALUES ($version, $applied);
                        """;
                    migration.Parameters.AddWithValue("$version", 1);
                    migration.Parameters.AddWithValue("$applied", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    await migration.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
                transaction.Commit();
                _initialized = true;
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<IReadOnlyList<ProjectLibraryEntry>> ListCoreAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Path, DocumentId, Title, SavedAtUtc, OpenedAtUtc FROM Projects ORDER BY OpenedAtUtc DESC, PathKey;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var entries = new List<ProjectLibraryEntry>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            entries.Add(new ProjectLibraryEntry(reader.GetString(0), new DocumentId(Guid.Parse(reader.GetString(1))),
                reader.GetString(2), DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture),
                DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture)));
        }

        return entries;
    }

    private static async Task RecordCoreAsync(SqliteConnection connection, SqliteTransaction? transaction, ProjectLibraryEntry entry, CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO Projects (PathKey, Path, DocumentId, Title, SavedAtUtc, OpenedAtUtc)
            VALUES ($key, $path, $document, $title, $saved, $opened)
            ON CONFLICT (PathKey) DO UPDATE SET Path = excluded.Path, DocumentId = excluded.DocumentId,
                Title = excluded.Title, SavedAtUtc = excluded.SavedAtUtc, OpenedAtUtc = excluded.OpenedAtUtc;
            """;
        command.Parameters.AddWithValue("$key", OperatingSystem.IsWindows() ? entry.Path.ToUpperInvariant() : entry.Path);
        command.Parameters.AddWithValue("$path", entry.Path);
        command.Parameters.AddWithValue("$document", entry.DocumentId.Value.ToString("D"));
        command.Parameters.AddWithValue("$title", entry.Title);
        command.Parameters.AddWithValue("$saved", entry.SavedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$opened", entry.OpenedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static ProjectLibraryEntry ValidateEntry(ProjectLibraryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Path);
        if (entry.DocumentId.Value == Guid.Empty || entry.Title is null || entry.Title.Length > 4096)
        {
            throw new InvalidDataException("Invalid project library metadata.");
        }

        return entry with { Path = Path.GetFullPath(entry.Path) };
    }

    public void Dispose()
    {
        if (!_gate.Wait(TimeSpan.FromSeconds(2)))
        {
            _disposed = true;
            return;
        }

        try { _disposed = true; }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { _disposed = true; }
        finally { _gate.Release(); }
    }
}
