using Fieldwork;
using System.Text.Json;
using System.Text.Json.Nodes;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var today = new DateOnly(2026, 12, 31);
var id = Guid.NewGuid();
var raw = JsonNode.Parse("""
    {"student_info":{"skills":["Go","Rust","C++"],"gpa":3.2,"phone":"123"},
     "academic_context":{"timetable_manual":[{"title":"Calculus"}]},"extra":{"keep":true}}
    """)!.AsObject();
var student = new Student(id, "example@example.com", "test", "Test", "IT", 2);
var plan = new Plan("Summary", null, [
    new("Monday", [new("Study Rust", "study", 30, "high")]),
    new("Thursday", [new("Read a paper", "study", 25, "medium")])
], []);
var account = new Snapshot(student, new(Guid.NewGuid(), id, raw, "COMPLETED", plan));
var workspace = new Workspace { Account = account };
Check(workspace.ImportWeek(today) == 2 && workspace.Entries[0].Date == new DateOnly(2027, 1, 4)
    && workspace.Entries[1].Date == today, "A rolling week should handle the year boundary");
workspace.Entries[0] = workspace.Entries[0] with { Done = true, Date = today };
workspace.FocusMinutes[today] = 25;
var copy = JsonSerializer.Deserialize<Workspace>(JsonSerializer.Serialize(workspace, Api.Json), Api.Json)!;
Check(copy.ImportWeek(today) == 0 && copy.Entries[0].Done && copy.FocusMinutes[today] == 25, "Reload duplicated moved tasks or lost progress");
var job = new Vacancy(1, "Rust engineer", "Test", "Remote", "Negotiable", "Google, C++", "", "", "", "active", "owner@example.com");
Check(job.MentionedSkills(account).SequenceEqual(["Rust", "C++"]), "Substring matches aren't skills");
var profile = Profile.From(account) with { Role = "Engineer" };
var payload = JsonSerializer.SerializeToNode(profile.BuildSync(account, copy.Account!), Api.Json)!;
var outgoing = payload["student_context"]![0]!["raw_input"]!;
Check(outgoing["student_info"]!["phone"]!.ToString() == "123" && outgoing["career_goals"]!["target_role"]!.ToString() == "Engineer"
    && JsonNode.DeepEquals(raw["extra"], outgoing["extra"]) && JsonNode.DeepEquals(raw["academic_context"], outgoing["academic_context"]),
    "Saving dropped data owned by another client");
copy.Account!.Context.RawInput["new_field"] = 1;
try
{
    profile.BuildSync(account, copy.Account);
    throw new Exception("Stale profile was accepted");
}
catch (InvalidOperationException) { }
Console.WriteLine("PASS: weekly import, offline round trip, profile merge, conflict detection and vacancy matching");

if (args.Length == 0) return;
var url = new Uri(args.Single());
Check(url.Host == "127.0.0.1" && url.Scheme == "http", "Use an isolated local backend");
using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = url };
var api = new Api(client);
using var timer = new CancellationTokenSource(TimeSpan.FromMinutes(2));
var ct = timer.Token;
var password = Guid.NewGuid().ToString();
var session = await api.Authenticate("test@example.com", password, true, ct);
var signedIn = await api.Authenticate("test@example.com", password, false, ct);
Check(session.StudentId == signedIn.StudentId, "Sign-in mismatch");
var initial = await api.Pull(session, ct);
var changes = new Profile("An Nguyễn", "Computer science", 2, "Backend developer", "Python, SQL", "Databases");
var saved = await api.SaveProfile(session, initial, changes, ct);
Check(Profile.From(saved) == changes, "Profile failed to round trip");
var roles = await api.Jobs(ct);
Check(roles.Any(r => r.IsSample), "Missing test catalogue");
await api.Apply(session, roles[0].Id, saved.Student, ct);
Check((await api.Applications(session, ct)).SetEquals([roles[0].Id]), "Application failed to round trip");
Console.WriteLine("PASS: FastAPI registration, login, sync, vacancy list and application");
var result = await api.PlanStatus(session, true, ct);
Check(result.Status == "PENDING", "Generation did not start");
while (result.Status == "PENDING")
{
    await Task.Delay(1000, ct);
    result = await api.PlanStatus(session, false, ct);
}
var generated = new Workspace { Account = await api.Pull(session, ct) };
Check(result.Status == "COMPLETED" && generated.ImportWeek(today) > 0, $"No usable AI tasks: {result.Status}");
Console.WriteLine($"PASS: FastAPI generation, polling, recovery and import ({generated.Entries.Count} tasks)");
