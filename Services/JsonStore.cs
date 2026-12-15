using System.Text.Json;
using System.Text.Json.Serialization;
using TufixCp.Models;

namespace TufixCp.Services;

/// <summary>
/// Thread-safe, atomic-write JSON persistence to per-user application data folder.
/// </summary>
public sealed class JsonStore : IDisposable
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private AppData _data;

    private JsonStore(string path, AppData data)
    {
        _path = path;
        _data = data;
    }

    public static async Task<JsonStore> OpenAsync(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (!File.Exists(path))
        {
            return new JsonStore(path, new AppData());
        }

        await using var stream = File.OpenRead(path);
        var data = await JsonSerializer.DeserializeAsync<AppData>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        });

        if (data is null)
        {
            throw new InvalidDataException("The local data file is empty or invalid.");
        }

        data.Users ??= [];
        data.Vehicles ??= [];
        data.Modules ??= [];
        data.WorkOrders ??= [];
        data.AuditEvents ??= [];

        return new JsonStore(path, data);
    }

    public async Task<T> ReadAsync<T>(Func<AppData, T> read)
    {
        await _gate.WaitAsync();
        try
        {
            return read(_data);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<T> UpdateAsync<T>(Func<AppData, T> update)
    {
        await _gate.WaitAsync();
        try
        {
            // Deep clone for transactional update
            var candidate = new AppData
            {
                Users = [.. _data.Users],
                Vehicles = [.. _data.Vehicles],
                Modules = [.. _data.Modules],
                WorkOrders = [.. _data.WorkOrders],
                AuditEvents = [.. _data.AuditEvents]
            };

            var result = update(candidate);

            // Atomic write: write to temp file, then move
            var temporaryPath = _path + ".tmp";
            await using (var stream = File.Create(temporaryPath))
            {
                await JsonSerializer.SerializeAsync(stream, candidate, _options);
                await stream.FlushAsync();
            }

            File.Move(temporaryPath, _path, true);
            _data = candidate;
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}