using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Fieldwork;

public sealed record Entry(Guid Id, DateOnly Date, string Title, int Minutes,
    bool Done = false, string? Origin = null);

public sealed record Student(Guid Id, string Email, string Username, string? DisplayName, string? Major, int StudentYear)
{
    [JsonIgnore] public string Name => string.IsNullOrWhiteSpace(DisplayName) ? Username : DisplayName;
}

public sealed record StudyTask(string Title, string Type, int DurationMin, string Priority);
public sealed record StudyDay(string Day, StudyTask[] Tasks);
public sealed record Stage(string Title, string Status, string AiInsight);
public sealed record Skills(string[] Strengths, string[] Weaknesses, string[] RecommendedFocus);
public sealed record Plan(string StudentSummary, Skills? SkillAnalysis, StudyDay[]? WeeklyStudyPlan, Stage[]? AcademicRoadmap)
{
    [JsonIgnore] public bool HasContent => !string.IsNullOrWhiteSpace(StudentSummary) || AcademicRoadmap?.Length > 0 ||
        WeeklyStudyPlan?.Any(d => d.Tasks?.Length > 0) == true;
}

public sealed record Context(Guid Id, Guid StudentId, JsonObject RawInput, string AiStatus, Plan? AiPlan);
public sealed record Snapshot(Student Student, Context Context);
public sealed record Generation(Guid StudentId, string Status, Plan? AiPlan);
public sealed record Vacancy(int Id, string Title, string Company, string Location, string Salary,
    string Description, string Gpa, string Languages, string OtherReqs, string Status, string PostedBy)
{
    [JsonIgnore] public bool IsSample => PostedBy == "system";
    public bool Matches(string query) => $"{Title} {Company} {Location} {Description} {OtherReqs}"
        .Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase);

    public IEnumerable<string> MentionedSkills(Snapshot account)
    {
        var text = $"{Title} {Description} {OtherReqs}";
        if (account.Context.RawInput["student_info"]?["skills"] is not JsonArray skills) yield break;
        foreach (var skill in skills.Select(s => s?.ToString()?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (skill is not { Length: > 0 and <= 80 }) continue;
            if (Regex.IsMatch(text, $@"(?<![\w+#]){Regex.Escape(skill)}(?![\w+#])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                yield return skill;
        }
    }
}

public sealed class Workspace
{
    public List<Entry> Entries { get; init; } = [];
    public Dictionary<DateOnly, int> FocusMinutes { get; init; } = [];
    public HashSet<int> Saved { get; init; } = [];
    public HashSet<int> Applied { get; set; } = [];
    public Vacancy[]? Vacancies { get; set; }
    public DateTime? JobsUpdated { get; set; }
    public Snapshot? Account { get; set; }
    [JsonIgnore] public Plan? Plan => Account?.Context.AiPlan;

    public static DateOnly Monday(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    // Keep accepted suggestions independent of the server's replaceable plan.
    public int ImportWeek(DateOnly today)
    {
        int added = 0;
        foreach (var day in Plan?.WeeklyStudyPlan ?? [])
        {
            var offset = Array.FindIndex(Days, name => name.Equals(day.Day?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (offset < 0) continue;
            var date = Monday(today).AddDays(offset);
            if (date < today) date = date.AddDays(7);
            foreach (var task in day.Tasks ?? [])
            {
                if (string.IsNullOrWhiteSpace(task.Title) || task.DurationMin is < 1 or > 480) continue;
                var origin = $"plan:{date:yyyy-MM-dd}:{task.Title.Trim().ToUpperInvariant()}";
                if (Entries.Any(e => e.Origin == origin)) continue;
                Entries.Add(new(Guid.NewGuid(), date, task.Title.Trim(), task.DurationMin, Origin: origin));
                added++;
            }
        }
        return added;
    }

    public static readonly string[] Days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];
}

public sealed record Profile(string Name, string Major, int Year, string Role, string Skills, string Courses)
{
    public static Profile From(Snapshot snapshot)
    {
        var raw = snapshot.Context.RawInput;
        var student = snapshot.Student;
        static string List(JsonNode? node) => node is JsonArray list
            ? string.Join(", ", list.Select(x => x?.ToString())) : node?.ToString() ?? "";
        return new(raw["student_info"]?["full_name"]?.ToString() ?? student.Name,
            raw["student_info"]?["major"]?.ToString() ?? student.Major ?? "", student.StudentYear,
            raw["career_goals"]?["target_role"]?.ToString() ?? "",
            List(raw["student_info"]?["skills"]), List(raw["academic_context"]?["current_courses"]));
    }

    public object BuildSync(Snapshot original, Snapshot fresh)
    {
        if (original.Student.Id != fresh.Student.Id || original.Context.Id != fresh.Context.Id ||
            original.Student != fresh.Student || !JsonNode.DeepEquals(original.Context.RawInput, fresh.Context.RawInput))
            throw new InvalidOperationException("Your profile changed on another device. Refresh your plan and reopen your profile before saving.");

        var before = From(fresh);
        var raw = fresh.Context.RawInput.DeepClone().AsObject();
        JsonObject Section(string key)
        {
            raw[key] ??= new JsonObject();
            return raw[key]!.AsObject();
        }
        static JsonNode Items(string text) => JsonSerializer.SerializeToNode(
            text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))!;

        var info = Section("student_info");
        info["full_name"] = Name;
        info["major"] = Major;
        if (Skills != before.Skills) info["skills"] = Items(Skills);
        if (Courses != before.Courses) Section("academic_context")["current_courses"] = Items(Courses);
        if (Role != before.Role) Section("career_goals")["target_role"] = Role;
        return new
        {
            students = new[] { new { fresh.Student.Id, fresh.Student.Email, display_name = Name, Major, student_year = Year } },
            student_context = new[] { new { fresh.Context.Id, fresh.Context.StudentId, raw_input = raw } }
        };
    }
}
