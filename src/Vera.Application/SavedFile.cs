using System.Text.Json;

namespace Vera.Application;

/// <summary>One of the tester's own JSON files. Changes are made one after another, and each starts from what is in the file, so none is lost.</summary>
internal sealed class SavedFile<T>(string path, Func<T> none, JsonSerializerOptions? options = null) : IDisposable
    where T : class
{
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>What is saved; nothing when there is no file or it can't be read.</summary>
    public async Task<T> LoadAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ReadAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return none();
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>Best effort: when the file can't be read or written, it stays as it is.</summary>
    public async Task UpdateAsync(Func<T, T> change, CancellationToken ct)
    {
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await WriteAsync(change(await ReadAsync(ct).ConfigureAwait(false)), ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            _one.Release();
        }
    }

    public void Dispose() => _one.Dispose();

    // A missing or broken file holds nothing to keep. One that can't be opened now does, so that is an error.
    private async Task<T> ReadAsync(CancellationToken ct)
    {
        try
        {
            var stream = File.OpenRead(path);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonSerializer.DeserializeAsync<T>(stream, options, ct).ConfigureAwait(false) ?? none();
            }
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            return none();
        }
    }

    // Written next to it and then put in its place: the other VERA (window or terminal) never reads half a file.
    private async Task WriteAsync(T value, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var stream = File.Create(temporary);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, value, options, ct).ConfigureAwait(false);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
