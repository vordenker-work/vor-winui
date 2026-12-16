using System.Windows;
using System.Windows.Controls;

namespace Fieldwork;

public partial class MainWindow
{
    private bool _planBusy;

    private void RefreshClick(object sender, RoutedEventArgs e) => _ = LoadPlan(false);
    private void GenerateClick(object sender, RoutedEventArgs e)
    {
        if (_expired || _session == null)
        {
            SignIn();
            if (_session != null) PlanTab.IsChecked = true;
            return;
        }
        if (_data.Account!.Context.RawInput.Count == 0) { EditProfile(); return; }
        if (_data.Plan?.HasContent == true &&
            !Confirm("Generate another plan?", "This replaces your shared roadmap. Tasks you've already added to your week will stay.")) return;
        _ = LoadPlan(true);
    }

    private async Task LoadPlan(bool generate)
    {
        if (_session is not { } session || _planBusy) return;
        var ct = _lifetime.Token;
        _planBusy = true;
        RenderPlan();
        try
        {
            var snapshot = await _api.Pull(session, ct);
            ct.ThrowIfCancellationRequested();
            _data.Account = snapshot;
            AccountLabel.Text = snapshot.Student.Name;
            Persist();
            if (!generate && snapshot.Context.AiStatus != "PENDING") return;
            for (int attempt = 0; attempt < 61; attempt++)
            {
                if (attempt > 0) await Task.Delay(3000, ct);
                var response = await _api.PlanStatus(session, generate && attempt == 0, ct);
                ct.ThrowIfCancellationRequested();
                var account = _data.Account!;
                _data.Account = account with
                {
                    Context = account.Context with
                    {
                        AiStatus = response.Status,
                        AiPlan = response.AiPlan?.HasContent == true ? response.AiPlan : account.Context.AiPlan
                    }
                };
                if (attempt == 0 || response.Status != "PENDING") Persist();
                if (response.Status != "PENDING")
                {
                    if (response.Status == "COMPLETED") Notify("Your study plan is ready in Roadmap.");
                    return;
                }
                if (attempt == 0) RenderPlan();
            }
            Notify("The server is still working. Refresh Roadmap later to check the result.");
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Report(ex); }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                _planBusy = false;
                RenderPlan();
            }
        }
    }

    private void RenderPlan()
    {
        var context = _data.Account?.Context;
        var plan = _data.Plan;
        Generate.IsEnabled = !_planBusy;
        RefreshPlan.IsEnabled = !_planBusy && _session != null && !_expired;
        Generate.Content = _expired || _session == null ? "Sign in" : context?.RawInput.Count == 0 ? "Edit profile" :
            _planBusy ? "Working…" : context?.AiStatus == "PENDING" ? "Retry generation" :
            plan?.HasContent == true ? "Regenerate" : "Generate plan";
        PlanHint.Text = context?.AiStatus switch
        {
            null => "Sign in to load a personal roadmap from your student account.",
            "PENDING" when _planBusy => "Generating on the server. You can keep using Fieldwork while you wait.",
            "PENDING" => "Still pending. Refresh to check, or retry generation after ten minutes.",
            "FAILED" => "Generation failed. Check that the MLX server is online, then try again.",
            _ when _planBusy => "Checking your saved plan…",
            _ => "AI suggestions based on your saved profile. Only the tasks you add go into your planner."
        };
        Roadmap.Children.Clear();
        if (plan?.HasContent != true)
        {
            var empty = new StackPanel();
            empty.Children.Add(Text("Turn a career goal into a week of study", "Subhead"));
            empty.Children.Add(Text("Add your major, skills and target role to your profile. Generate a roadmap, then bring the suggested sessions into My week.", "Hint", 8));
            if (_session != null)
            {
                var edit = ActionButton("Edit profile", AccountClick, "Quiet");
                edit.HorizontalAlignment = HorizontalAlignment.Left;
                empty.Children.Add(edit);
            }
            Roadmap.Children.Add(Card(empty));
            return;
        }
        var overview = new StackPanel();
        overview.Children.Add(Text(plan.StudentSummary, "Subhead"));
        void Row(string label, string[]? values)
        {
            if (values?.Length > 0) overview.Children.Add(Text(label + "   ·   " + string.Join("  /  ", values), "Hint", 10));
        }
        Row("Strengths", plan.SkillAnalysis?.Strengths);
        Row("Areas to develop", plan.SkillAnalysis?.Weaknesses);
        Row("Next focus", plan.SkillAnalysis?.RecommendedFocus);
        Roadmap.Children.Add(Card(overview));
        int index = 0;
        foreach (var stage in plan.AcademicRoadmap ?? [])
        {
            var stagePanel = new StackPanel();
            stagePanel.Children.Add(Text($"{++index:00}    {stage.Title}", "Subhead"));
            stagePanel.Children.Add(Text(stage.AiInsight, "Hint", 6));
            Roadmap.Children.Add(Card(stagePanel));
        }
        if (plan.WeeklyStudyPlan?.Length is not > 0) return;
        var suggestions = new StackPanel();
        var header = new DockPanel();
        Right(header, ActionButton("Add next 7 days", (_, _) =>
        {
            var count = _data.ImportWeek(Today);
            if (Persist()) Notify(count == 0 ? "No new dated suggestions to add." : $"Added {count} tasks to the next seven days on this PC.");
            if (count > 0)
            {
                WeekTab.IsChecked = true;
                SelectDay(Today);
            }
        }, "Primary"));
        header.Children.Add(Text("Suggested sessions", "Subhead"));
        suggestions.Children.Add(header);
        foreach (var day in plan.WeeklyStudyPlan)
        {
            foreach (var task in day.Tasks ?? [])
            {
                var row = new DockPanel { Margin = new(0, 12, 0, 0) };
                Right(row, Text($"   {task.DurationMin} min", "Hint"));
                var label = Text(day.Day, "Hint");
                label.Width = 104;
                row.Children.Add(label);
                row.Children.Add(Text(task.Title));
                suggestions.Children.Add(row);
            }
        }
        Roadmap.Children.Add(Card(suggestions));
    }
}
