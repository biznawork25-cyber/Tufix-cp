using System.Text.Json;
using System.Text.Json.Serialization;

namespace TufixCp.Domain.Components;

/// <summary>
/// File-backed <see cref="IStateJournal"/> for the simulator and small deployments.
/// One JSON document per journal: the pending pre-operation snapshot, if any.
///
/// Crash-safety strategy: writes go to a temp file and are atomically moved over the
/// target, so power loss mid-write leaves either the previous or the new document —
/// never a half-written one. A pending backup that survives a restart means an
/// operation was interrupted; <see cref="ComponentOperationExecutor.Recover"/> restores it.
/// </summary>
public sealed class FileStateJournal : IStateJournal
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _gate = new();
    private readonly string _path;
    private ComponentBackup? _cached;

    public FileStateJournal(string directory, string componentId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(componentId);
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, $"{Sanitize(componentId)}.journal.json");
    }

    /// <summary>Path of the backing JSON document (useful for diagnostics).</summary>
    public string FilePath => _path;

    public void RecordBackup(ComponentBackup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        lock (_gate)
        {
            _cached = backup;
            WriteAtomic(backup);
        }
    }

    public ComponentBackup? TryGetPendingBackup()
    {
        lock (_gate)
        {
            if (_cached is not null)
                return _cached;
            _cached = Read();
            return _cached;
        }
    }

    public void Clear(string transactionId)
    {
        lock (_gate)
        {
            var pending = _cached ?? Read();
            if (pending is null || pending.TransactionId != transactionId)
                return;
            _cached = null;
            if (File.Exists(_path))
                File.Delete(_path);
        }
    }

    private void WriteAtomic(ComponentBackup backup)
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(backup, SerializerOptions));
        File.Move(temp, _path, overwrite: true);
    }

    private ComponentBackup? Read()
    {
        if (!File.Exists(_path))
            return null;
        try
        {
            return JsonSerializer.Deserialize<ComponentBackup>(File.ReadAllText(_path), SerializerOptions);
        }
        catch (JsonException)
        {
            // A torn document is treated as "no pending operation" — the previous
            // atomic move guarantees this can only happen for the temp file, never
            // the real one, so this path is defensive only.
            return null;
        }
    }

    private static string Sanitize(string componentId)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(componentId.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}
