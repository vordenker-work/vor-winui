using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Fieldwork;

public partial class MainWindow
{
    private bool _checkedJobs;
    private bool _jobsBusy;
    private int? _picked;

    private void ReloadJobs(object sender, RoutedEventArgs e) => _ = LoadJobs();
    private void FilterChanged(object sender, SelectionChangedEventArgs e) { if (_ready) RenderJobs(); }
    private void SearchChanged(object sender, TextChangedEventArgs e) { if (_ready) RenderJobs(); }

    private async Task LoadJobs()
    {
        if (_jobsBusy) return;
        var ct = _lifetime.Token;
        var session = _session;
        _jobsBusy = true;
        RenderJobs();
        try
        {
            var jobs = await _api.Jobs(ct);
            ct.ThrowIfCancellationRequested();
            _data.Vacancies = jobs;
            _data.JobsUpdated = DateTime.Now;
            if (session != null)
            {
                var applied = await _api.Applications(session, ct);
                ct.ThrowIfCancellationRequested();
                _data.Applied = applied;
            }
            _checkedJobs = true;
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Report(ex); }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                _jobsBusy = false;
                Persist();
                RenderJobs();
            }
        }
    }

    private void RenderJobs()
    {
        RefreshJobs.IsEnabled = !_jobsBusy;
        var list = (_data.Vacancies ?? []).Where(job => job.Matches(Search.Text) && Filter.SelectedIndex switch
        {
            1 => job.Status == "active",
            2 => _data.Saved.Contains(job.Id),
            3 => _data.Applied.Contains(job.Id),
            _ => true
        }).OrderBy(job => job.Status == "closed").ToList();
        JobsHint.Text = _jobsBusy ? "Contacting the server…" :
            _data.JobsUpdated == null ? "No cached listings. Refresh to try again." :
            $"{list.Count} roles   ·   Last updated {_data.JobsUpdated:g}   ·   Saved roles stay on this PC";
        Vacancies.Items.Clear();
        ListBoxItem? selected = null;
        foreach (var job in list)
        {
            var row = new StackPanel { Margin = new(8, 10, 8, 10) };
            var title = Text(job.Title);
            title.FontWeight = FontWeights.SemiBold;
            row.Children.Add(title);
            row.Children.Add(Text($"{job.Company}   ·   {job.Location}", "Hint", 4));
            var flags = new List<string>();
            if (job.IsSample) flags.Add("Sample");
            if (_data.Applied.Contains(job.Id)) flags.Add("Applied");
            if (_data.Saved.Contains(job.Id)) flags.Add("Saved");
            if (job.Status == "closed") flags.Add("Closed");
            if (flags.Count > 0)
            {
                var state = Text(string.Join("   ·   ", flags), null, 5);
                state.Foreground = Colour("Green");
                row.Children.Add(state);
            }
            var item = new ListBoxItem { Tag = job, Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(item, $"{job.Title}, {job.Company}, {string.Join(", ", flags)}");
            Vacancies.Items.Add(item);
            if (job.Id == _picked) selected = item;
        }
        if (list.Count > 0) Vacancies.SelectedItem = selected ?? Vacancies.Items[0];
        else
        {
            Details.Children.Clear();
            Details.Children.Add(Text(_jobsBusy ? "Loading…" : _data.Vacancies == null ? "Listings unavailable" :
                Filter.SelectedIndex == 3 && _session == null ? "Sign in to see applications." : "No matching roles", "Subhead"));
        }
    }

    private void SelectJob(object sender, SelectionChangedEventArgs e)
    {
        if (Vacancies.SelectedItem is not ListBoxItem { Tag: Vacancy job }) return;
        _picked = job.Id;
        Details.Children.Clear();
        JobScroll.ScrollToHome();
        Details.Children.Add(Text(job.Title, "Heading"));
        Details.Children.Add(Text($"{job.Company}   ·   {job.Location}   ·   {job.Salary}", "Hint", 8));
        var actions = new WrapPanel { Margin = new(0, 15, 0, 0) };
        var applied = _data.Applied.Contains(job.Id);
        var apply = ActionButton(job.IsSample ? "Sample role" : applied ? "Applied" : job.Status != "active" ? "Closed" :
            _session == null || _expired ? "Sign in to apply" : "Apply", (_, _) => _ = Apply(job), "Primary");
        apply.IsEnabled = !job.IsSample && !applied && job.Status == "active" && !_jobsBusy;
        actions.Children.Add(apply);
        var save = ActionButton(_data.Saved.Contains(job.Id) ? "Unsave" : "Save", (_, _) =>
        {
            if (!_data.Saved.Add(job.Id)) _data.Saved.Remove(job.Id);
            Persist();
            RenderJobs();
        });
        save.Margin = new(8, 0, 8, 0);
        actions.Children.Add(save);
        actions.Children.Add(ActionButton("Plan preparation", (_, _) =>
            EditTask(new(Guid.NewGuid(), Today, $"Prepare for {job.Title} at {job.Company}", 45, Origin: $"job:{job.Id}"), true)));
        Details.Children.Add(actions);
        if (job.IsSample) Details.Children.Add(Text("Practice listing from the demo catalogue. No recruiter receives applications.", "Hint", 10));
        void Section(string label, string? body)
        {
            if (string.IsNullOrWhiteSpace(body)) return;
            Details.Children.Add(Text(label, "Subhead", 20));
            Details.Children.Add(Text(body, null, 6));
        }
        if (_data.Account != null) Section("Your skills mentioned here", string.Join("   ·   ", job.MentionedSkills(_data.Account)));
        Section("About the role", job.Description.Replace("### ", "").Replace("\n- ", "\n• "));
        Section("Requirements", job.OtherReqs);
        Section("Languages", job.Languages);
        Section("GPA", job.Gpa);
    }

    private async Task Apply(Vacancy job)
    {
        if (_jobsBusy) return;
        if (_session is not { } session || _expired || _data.Account is not { } account)
        {
            SignIn();
            if (_session != null && !_expired)
            {
                _picked = job.Id;
                JobsTab.IsChecked = true;
            }
            return;
        }
        var student = account.Student;
        if (!Confirm($"Apply to {job.Company}?",
            $"{job.Title}\n\nSend {student.Name}, {student.Email}, {student.Major} and year {student.StudentYear} to the recruiter? No CV is attached. The service also announces your name and role in shared chat.")) return;

        var ct = _lifetime.Token;
        _jobsBusy = true;
        RenderJobs();
        try
        {
            // The server updates an existing application on repeat POST. Check first; never auto-retry.
            var applied = await _api.Applications(session, ct);
            ct.ThrowIfCancellationRequested();
            _data.Applied = applied;
            if (applied.Contains(job.Id)) Notify("You have already applied for this role.");
            else
            {
                await _api.Apply(session, job.Id, student, ct);
                ct.ThrowIfCancellationRequested();
                applied.Add(job.Id);
                Notify($"Applied to {job.Company}.");
            }
            Persist();
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Report(ex); }
        finally
        {
            if (!ct.IsCancellationRequested) { _jobsBusy = false; RenderJobs(); }
        }
    }
}
