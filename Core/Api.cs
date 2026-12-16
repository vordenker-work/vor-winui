using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text;

namespace Fieldwork;

public sealed record Session(Guid StudentId, string AccessToken);
public sealed class ExpiredSession() : Exception("Your session has expired. Sign in again to reconnect.");

public sealed class Api(HttpClient client)
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    private async Task<T> Request<T>(string path, Session? session, CancellationToken ct, object? payload = null)
    {
        using var request = new HttpRequestMessage(payload is null ? HttpMethod.Get : HttpMethod.Post, path);
        if (session != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        if (payload != null)
            request.Content = new StringContent(JsonSerializer.Serialize(payload, Json), Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request, ct);
        if (session != null && response.StatusCode == HttpStatusCode.Unauthorized) throw new ExpiredSession();
        if (!response.IsSuccessStatusCode)
        {
            var message = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Check your email address and password.",
                HttpStatusCode.Conflict => "This account already exists. Try signing in.",
                HttpStatusCode.UnprocessableEntity => "Check the email address and required fields.",
                HttpStatusCode.BadRequest when path.Contains("/apply") => "This role is no longer accepting applications.",
                HttpStatusCode.BadRequest when path.StartsWith("ai/") => "Save your academic profile before generating a plan.",
                _ => $"The service returned {(int)response.StatusCode}. Refresh and try again."
            };
            throw new InvalidOperationException(message);
        }
        return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(ct), Json)
            ?? throw new JsonException();
    }

    public async Task<Session> Authenticate(string email, string password, bool register, CancellationToken ct)
    {
        var session = await Request<Session>(register ? "auth/register" : "auth/login", null, ct, new { email, password });
        if (session.StudentId == Guid.Empty || string.IsNullOrWhiteSpace(session.AccessToken)) throw new JsonException();
        return session;
    }

    public async Task<Snapshot> Pull(Session session, CancellationToken ct)
    {
        var snapshot = await Request<Snapshot>("sync/context", session, ct);
        if (snapshot.Student?.Id != session.StudentId || snapshot.Context?.StudentId != session.StudentId ||
            snapshot.Context.RawInput == null) throw new JsonException();
        return snapshot;
    }

    public async Task<Snapshot> SaveProfile(Session session, Snapshot original, Profile profile, CancellationToken ct)
    {
        var fresh = await Pull(session, ct);
        await Request<JsonElement>("sync", session, ct, profile.BuildSync(original, fresh));
        return await Pull(session, ct);
    }

    public async Task<Generation> PlanStatus(Session session, bool start, CancellationToken ct)
    {
        var response = start
            ? await Request<Generation>("ai/generate_academic_plan", session, ct, new { })
            : await Request<Generation>("ai/academic_plan_status", session, ct);
        if (response.StudentId != session.StudentId || response.Status is not ("PENDING" or "COMPLETED" or "FAILED" or "EMPTY"))
            throw new JsonException();
        return response;
    }

    public Task<Vacancy[]> Jobs(CancellationToken ct) => Request<Vacancy[]>("jobs", null, ct);
    public Task<HashSet<int>> Applications(Session session, CancellationToken ct) =>
        Request<HashSet<int>>("applications/me", session, ct);
    public Task Apply(Session session, int jobId, Student student, CancellationToken ct) =>
        Request<JsonElement>($"jobs/{jobId}/apply", session, ct, new { display_name = student.Name, student.Major, student.StudentYear });
}
