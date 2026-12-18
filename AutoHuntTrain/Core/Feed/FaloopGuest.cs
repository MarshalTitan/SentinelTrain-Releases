using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AutoHuntTrain.Core.Feed;

// One read at a time, requested only by a searching ride. No timers, account,
// browser cookies, sockets, player data, posting or persisted session.
internal sealed class FaloopGuest : IDisposable
{
    private sealed record Result(List<FaloopWindow>? Rows, string? Error = null, int RetrySeconds = 30);
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(6),
        MaxResponseContentBufferSize = 4 * 1024 * 1024,
    };
    private Task<Result>? pending;
    internal bool HasPending => pending != null;
    private DateTime next;
    private uint requestedWorld;
    private string? token;
    private DateTime refresh;
    internal string Status { get; private set; } = "Faloop · waiting for an in-progress train.";

    internal FaloopGuest()
    {
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SentinelTrain/" + typeof(FaloopGuest).Assembly.GetName().Version);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    // Poll from the framework. An old world result is never applied to a new world.
    internal bool Poll(in Announcement plan, DateTime now, CancellationToken cancel, out List<FaloopWindow>? rows, bool activeRide = false)
    {
        rows = null;
        if (!plan.IsTrain || plan.World.Id == 0 || cancel.IsCancellationRequested || (!activeRide && plan.PastTrainListingAt(now))
            || now - plan.EarliestStartAtUtc < TimeSpan.FromSeconds(30)) return false;
        if (pending is { } work)
        {
            if (!work.IsCompleted) return true;
            pending = null;
            var result = work.GetAwaiter().GetResult();
            if (result.Error != null)
            {
                Status = $"Faloop · {result.Error}. Listening for other reports and links.";
                next = now.AddSeconds(result.RetrySeconds);
            }
            else if (requestedWorld == plan.World.Id)
            {
                rows = result.Rows;
                Status = $"Faloop · {plan.World.Name} checked at {now:HH:mm:ss} UTC.";
            }
        }
        if (now < next || rows != null) return false;
        var dc = plan.World.DataCenterName;
        if (string.IsNullOrWhiteSpace(dc) || !dc.All(char.IsAsciiLetter)) return false;
        requestedWorld = plan.World.Id;
        next = now.AddSeconds(30);
        Status = $"Faloop · checking {plan.World.Name} for recent A ranks…";
        pending = ReadAsync(dc.ToLowerInvariant(), plan.World.Name, cancel);
        return true;
    }

    private static Result Failure(HttpResponseMessage reply)
        => new(null, $"guest request returned HTTP {(int)reply.StatusCode}",
            reply.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests ? 1800 : 120);

    private async Task<Result> ReadAsync(string dc, string world, CancellationToken cancel)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            var ct = timeout.Token;
            if (token == null || DateTime.UtcNow >= refresh)
            {
                using var guest = await http.PostAsJsonAsync("https://faloop.app/api/auth/user/refresh",
                    new { sessionId = (string?)null }, ct).ConfigureAwait(false);
                if (!guest.IsSuccessStatusCode) return Failure(guest);
                using var auth = JsonDocument.Parse(await guest.Content.ReadAsStreamAsync(ct).ConfigureAwait(false));
                var key = auth.RootElement.GetProperty("data").GetProperty("token").GetString();
                if (string.IsNullOrWhiteSpace(key) || key.Length > 8192 || key.Any(char.IsControl))
                    return new(null, "guest session unavailable", 120);
                token = key;
                refresh = DateTime.UtcNow.AddMinutes(20);
            }
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://faloop.app/api/app/data-center/" + dc);
            if (!request.Headers.TryAddWithoutValidation("Authorization", token))
                return new(null, "guest session unavailable", 120);
            using var reply = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (reply.StatusCode == HttpStatusCode.Unauthorized) token = null;
            if (!reply.IsSuccessStatusCode) return Failure(reply);
            using var snapshot = JsonDocument.Parse(await reply.Content.ReadAsStreamAsync(ct).ConfigureAwait(false));
            return new(FaloopWindows.Read(snapshot.RootElement, world, DateTime.UtcNow));
        }
        catch (OperationCanceledException)
        {
            return new(null, cancel.IsCancellationRequested ? "search cancelled" : "guest request timed out",
                cancel.IsCancellationRequested ? 0 : 90);
        }
        catch (Exception)
        {
            // Do not log request headers, authentication data or error bodies.
            return new(null, "guest data unavailable", 120);
        }
    }

    public void Dispose()
    {
        http.Dispose();
        token = null;
    }
}
