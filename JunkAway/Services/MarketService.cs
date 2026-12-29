using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using JunkAway.Core;

namespace JunkAway.Services;

/// <summary>Fetches and caches prices for one world from Universalis. Only item ids and the world are ever sent.</summary>
internal sealed class MarketService : IDisposable
{
    /// <summary>Limit of the API.</summary>
    private const int BatchSize = 100;

    private const int Attempts = 3;

    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RetryAfterError = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<uint, (MarketQuote Quote, DateTimeOffset FetchedAt)> cache = [];
    private readonly CancellationTokenSource disposal = new();
    private readonly HttpClient http;
    private CancellationTokenSource? current;
    private DateTimeOffset lastError = DateTimeOffset.MinValue;
    private uint world;
    private int version;

    public MarketService()
    {
        this.http = new HttpClient { BaseAddress = new Uri("https://universalis.app/api/v2/"), Timeout = TimeSpan.FromSeconds(20) };
        this.http.DefaultRequestHeaders.UserAgent.ParseAdd($"JunkAway/{typeof(MarketService).Assembly.GetName().Version}");
    }

    public bool IsLoading => this.current is not null;

    public string? Error { get; private set; }

    /// <summary>Increases whenever new prices arrive.</summary>
    public int Version => Volatile.Read(ref this.version);

    public MarketQuote? Get(uint itemId) => this.cache.TryGetValue(itemId, out var entry) ? entry.Quote : null;

    /// <summary>Loads whatever is missing or outdated. Call from the framework thread.</summary>
    public void Request(uint worldId, IEnumerable<uint> itemIds, bool force)
    {
        if (worldId != this.world)
        {
            this.current?.Cancel();
            this.current = null;
            this.cache.Clear();
            this.world = worldId;
        }

        var now = DateTimeOffset.UtcNow;
        if (worldId == 0 || this.IsLoading || (!force && now - this.lastError < RetryAfterError))
            return;

        var wanted = itemIds
            .Distinct()
            .Where(id => force || !this.cache.TryGetValue(id, out var entry) || now - entry.FetchedAt > CacheTime)
            .ToList();
        if (wanted.Count == 0)
            return;

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(this.disposal.Token);
        this.current = cancellation;
        this.Error = null;
        _ = this.LoadAsync(worldId, wanted, cancellation);
    }

    public void Dispose()
    {
        this.disposal.Cancel();
        this.http.Dispose();
        this.disposal.Dispose();
    }

    private async Task LoadAsync(uint worldId, List<uint> itemIds, CancellationTokenSource cancellation)
    {
        try
        {
            foreach (var batch in itemIds.Chunk(BatchSize))
            {
                var json = await this.FetchAsync($"aggregated/{worldId}/{string.Join(',', batch)}", cancellation.Token).ConfigureAwait(false);
                var quotes = (json is null ? [] : UniversalisParser.ParseAggregated(json, worldId)).ToDictionary(q => q.ItemId);
                cancellation.Token.ThrowIfCancellationRequested();

                // Items the service cannot look up must not be mistaken for items without any demand.
                var now = DateTimeOffset.UtcNow;
                foreach (var id in batch)
                    this.cache[id] = (quotes.GetValueOrDefault(id) ?? MarketQuote.Unknown(id), now);
                Interlocked.Increment(ref this.version);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Character or world changed, or the plugin is unloading.
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "Could not load market prices");
            this.lastError = DateTimeOffset.UtcNow;
            this.Error = ex is HttpRequestException { StatusCode: { } status } ? $"Universalis answered {(int)status}" : "Universalis cannot be reached";
        }
        finally
        {
            Interlocked.CompareExchange(ref this.current, null, cancellation);
            Interlocked.Increment(ref this.version);
        }
    }

    private async Task<string?> FetchAsync(string path, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var response = await this.http.GetAsync(path, token).ConfigureAwait(false);

            // Returned when the service knows none of the requested items, for example right after a game patch.
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
                return null;

            var temporary = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            if (!temporary || attempt == Attempts)
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            }

            await Task.Delay(TimeSpan.FromSeconds(attempt * 2), token).ConfigureAwait(false);
        }
    }
}
