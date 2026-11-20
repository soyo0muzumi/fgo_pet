namespace FgoPet.App.CardDeck;

/// <summary>Bounded host-owned PNG icon and thumbnail cache for web.localImage requests.</summary>
public sealed class CardDeckIconStore
{
    private const int MaxEntries = 32;
    private const int MaxDataUrlLength = 5_592_432;
    private const string PngDataPrefix = "data:image/png;base64,";

    private readonly object _gate = new();
    private readonly Dictionary<string, string> _entries = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public string? RegisterPngDataUrl(string? pngDataUrl)
    {
        if (string.IsNullOrWhiteSpace(pngDataUrl)
            || pngDataUrl.Length > MaxDataUrlLength
            || !pngDataUrl.StartsWith(PngDataPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        lock (_gate)
        {
            var id = "icon-" + Guid.NewGuid().ToString("N")[..12];
            _entries[id] = pngDataUrl;
            _order.Enqueue(id);

            while (_entries.Count > MaxEntries && _order.TryDequeue(out var oldest))
            {
                if (!string.Equals(oldest, id, StringComparison.Ordinal))
                {
                    _entries.Remove(oldest);
                }
            }

            return id;
        }
    }

    public Task<string?> LoadAsync(string assetId, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<string?>(cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(assetId))
        {
            return Task.FromResult<string?>(null);
        }

        lock (_gate)
        {
            return Task.FromResult(_entries.GetValueOrDefault(assetId));
        }
    }

    public void Remove(string? assetId)
    {
        if (string.IsNullOrWhiteSpace(assetId))
        {
            return;
        }

        lock (_gate)
        {
            _entries.Remove(assetId);
        }
    }
}
