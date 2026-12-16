using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Fieldwork;

public partial class MainWindow
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);
    private DateOnly _date = Today;
    private readonly DispatcherTimer _ticker = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Stopwatch _elapsed = new();
    private Guid? _focus;
    private int _minutes = 25;
    private static int Minutes(ComboBox box) => int.Parse(((string)box.SelectedItem).Split(' ')[0]);

    private void Previous(object sender, RoutedEventArgs e) => SelectDay(_date.AddDays(-7));
    private void Next(object sender, RoutedEventArgs e) => SelectDay(_date.AddDays(7));
    private void TodayClick(object sender, RoutedEventArgs e) => SelectDay(Today);

    private void SelectDay(DateOnly date)
    {
        _date = date;
        RenderWeek();
    }

    private void RenderWeek()
    {
        Month.Text = _date.ToString("MMMM yyyy");
        Dates.Children.Clear();
        var monday = Workspace.Monday(_date);
        for (int i = 0; i < 7; i++)
        {
            var day = monday.AddDays(i);
            bool selected = day == _date;
            var count = _data.Entries.Count(x => x.Date == day && !x.Done);
            var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var label = Text(day.ToString("ddd"));
            label.FontSize = 13;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            content.Children.Add(label);
            var number = Text(day.Day.ToString(), null, 2);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            number.FontSize = 22;
            content.Children.Add(number);
            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 12 };
            for (int j = 0; j < Math.Min(count, 3); j++)
                dots.Children.Add(new Border { Background = selected ? Colour("Tint") : Colour("Green"), CornerRadius = new(3),
                    Width = 5, Height = 5, Margin = new(2, 4, 2, 0) });
            content.Children.Add(dots);
            var button = ActionButton("", (_, _) => SelectDay(day), selected ? "Primary" : null);
            button.Content = content;
            button.Padding = new(2, 9, 2, 7);
            button.Margin = new(4, 0, 4, 0);
            if (day == Today && !selected) button.BorderBrush = Colour("Green");
            button.ToolTip = $"{day:dddd, d MMMM} · {count} remaining";
            AutomationProperties.SetName(button, button.ToolTip.ToString());
            Dates.Children.Add(button);
        }

        var items = _data.Entries.Where(x => x.Date == _date).OrderBy(x => x.Done).ToList();
        DayHeading.Text = (_date == Today ? "Today" : _date.ToString("dddd")) + _date.ToString(", d MMM");
        int remaining = items.Where(x => !x.Done).Sum(x => x.Minutes);
        Totals.Text = items.Count == 0 ? "" : $"{items.Count(x => x.Done)} of {items.Count} done   ·   {remaining} min left";
        Tasks.Children.Clear();
        if (items.Count == 0)
        {
            var panel = new StackPanel { Margin = new(4, 10, 4, 10) };
            panel.Children.Add(Text("No tasks scheduled", "Subhead"));
            panel.Children.Add(Text("Type a task above and press Enter, or pick a vacancy to prepare for.", "Hint", 6));
            var browse = ActionButton("Browse opportunities  →", (_, _) => JobsTab.IsChecked = true, "Quiet");
            browse.HorizontalAlignment = HorizontalAlignment.Left;
            browse.Margin = new(-9, 8, 0, 0);
            panel.Children.Add(browse);
            Tasks.Children.Add(Card(panel));
        }
        foreach (var item in items) Tasks.Children.Add(TaskRow(item));

        var current = Workspace.Monday(Today);
        var week = _data.Entries.Where(x => Workspace.Monday(x.Date) == current).ToList();
        int complete = week.Count(x => x.Done);
        Progress.Maximum = Math.Max(week.Count, 1);
        Progress.Value = complete;
        WeekSummary.Text = $"{complete} of {week.Count} tasks completed";
        int time = _data.FocusMinutes.Where(x => Workspace.Monday(x.Key) == current).Sum(x => x.Value);
        FocusSummary.Text = $"{time / 60} h {time % 60} min of focused study";
        PlanLink.Content = _session == null ? "Connect your student account  →" : "View your roadmap  →";
        FocusTitle.Text = _data.Entries.Find(x => x.Id == _focus)?.Title ?? "Free focus";
    }

    private Border TaskRow(Entry item)
    {
        var row = new DockPanel();
        var edit = ActionButton("Edit", (_, _) => EditTask(item), "Quiet");
        edit.ToolTip = "Edit, reschedule or delete";
        Right(row, edit);
        if (!item.Done)
        {
            var focus = ActionButton(_focus == item.Id ? "Selected" : "Focus", (_, _) =>
            {
                if (_focus == item.Id || !CanReset()) return;
                ResetTimer();
                _focus = item.Id;
                RenderWeek();
                StartButton.Focus();
            }, "Quiet");
            Right(row, focus);
        }
        var check = new CheckBox { IsChecked = item.Done, VerticalAlignment = VerticalAlignment.Center, MinWidth = 28 };
        AutomationProperties.SetName(check, $"Complete {item.Title}");
        check.Click += (_, _) =>
        {
            _data.Entries[_data.Entries.IndexOf(item)] = item with { Done = !item.Done };
            Persist();
            RenderWeek();
        };
        row.Children.Add(check);
        var lines = new StackPanel { Margin = new(6, 0, 10, 0) };
        var title = Text(item.Title);
        title.FontWeight = FontWeights.SemiBold;
        if (item.Done)
        {
            title.TextDecorations = TextDecorations.Strikethrough;
            title.Foreground = Colour("Muted");
        }
        lines.Children.Add(title);
        string source = item.Origin?.StartsWith("plan:") == true ? "   ·   Roadmap" :
            item.Origin?.StartsWith("job:") == true ? "   ·   Job preparation" : "";
        lines.Children.Add(Text($"{item.Minutes} min{source}", "Hint", 3));
        row.Children.Add(lines);
        var card = Card(row);
        card.Padding = new(14, 12, 10, 12);
        if (item.Id == _focus) card.BorderBrush = Colour("Green");
        return card;
    }

    private void QuickKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        AddClick(sender, e);
    }

    private void AddClick(object sender, RoutedEventArgs e)
    {
        var title = QuickAdd.Text.Trim();
        if (title.Length == 0) { QuickAdd.Focus(); return; }
        _data.Entries.Add(new(Guid.NewGuid(), _date, title, Minutes(Duration)));
        QuickAdd.Clear();
        Persist();
        RenderWeek();
        QuickAdd.Focus();
    }

    private void EditTask(Entry item, bool create = false)
    {
        var form = new Form(this, create ? "Plan preparation" : "Edit task");
        if (item.Origin?.StartsWith("job:") == true && int.TryParse(item.Origin[4..], out int jobId) &&
            _data.Vacancies?.FirstOrDefault(j => j.Id == jobId) is { } job)
        {
            form.Note($"{job.Title}   ·   {job.Company}\n{(string.IsNullOrWhiteSpace(job.OtherReqs) ? job.Description : job.OtherReqs)}");
            if (!create) form.Extra("View role", () =>
            {
                form.Close();
                Search.Clear();
                Filter.SelectedIndex = 0;
                _picked = job.Id;
                RenderJobs();
                JobsTab.IsChecked = true;
            });
        }
        var title = form.Field("Task", item.Title);
        var date = new DatePicker { SelectedDate = item.Date.ToDateTime(TimeOnly.MinValue) };
        form.Add("Scheduled for", date);
        var duration = form.Field("Minutes", item.Minutes.ToString());
        if (!create)
        {
            form.Extra("Delete", () =>
            {
                if (!Confirm("Delete task?", item.Title)) return;
                _data.Entries.Remove(item);
                if (_focus == item.Id) _focus = null;
                Persist();
                form.Close();
                RenderWeek();
            });
        }
        form.Submit("Save task", _ =>
        {
            if (title.Text.Trim() == "" || date.SelectedDate == null ||
                !int.TryParse(duration.Text, out int minutes) || minutes is < 1 or > 480)
                throw new InvalidOperationException("Enter a title, a date and 1–480 minutes.");
            var updated = item with { Title = title.Text.Trim(), Date = DateOnly.FromDateTime(date.SelectedDate.Value), Minutes = minutes };
            if (create) _data.Entries.Add(updated);
            else _data.Entries[_data.Entries.IndexOf(item)] = updated;
            Persist();
            WeekTab.IsChecked = true;
            SelectDay(updated.Date);
            return Task.CompletedTask;
        });
        form.ShowDialog();
    }

    private void IntervalChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Intervals.SelectedItem == null) return;
        _minutes = Minutes(Intervals);
        Clock.Text = $"{_minutes:00}:00";
    }

    private void StartClick(object sender, RoutedEventArgs e)
    {
        if (_elapsed.IsRunning)
        {
            _elapsed.Stop();
            _ticker.Stop();
            StartButton.Content = "Resume";
        }
        else
        {
            Intervals.IsEnabled = false;
            _elapsed.Start();
            _ticker.Start();
            StartButton.Content = "Pause";
        }
    }

    private bool CanReset() => _elapsed.Elapsed == TimeSpan.Zero ||
        Confirm("End focus session?", "Only completed focus sessions count towards your weekly total.");

    private void ResetClick(object sender, RoutedEventArgs e)
    {
        if (CanReset()) { ResetTimer(); RenderWeek(); }
    }

    private void ResetTimer()
    {
        _ticker.Stop();
        _elapsed.Reset();
        _focus = null;
        Intervals.IsEnabled = true;
        StartButton.Content = "Start";
        Clock.Text = $"{_minutes:00}:00";
        Title = "Fieldwork";
    }

    private void Tick(object? sender, EventArgs e)
    {
        var left = _minutes * 60 - (int)_elapsed.Elapsed.TotalSeconds;
        if (left > 0)
        {
            Clock.Text = $"{left / 60:00}:{left % 60:00}";
            Title = $"{Clock.Text}  ·  Fieldwork";
            return;
        }
        _data.FocusMinutes[Today] = _data.FocusMinutes.GetValueOrDefault(Today) + _minutes;
        ResetTimer();
        RenderWeek();
        if (Persist()) Notify($"Session complete. {_minutes} focused minutes recorded.");
        System.Media.SystemSounds.Asterisk.Play();
    }
}
