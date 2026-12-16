using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Fieldwork;

public partial class MainWindow
{
    private sealed class Form : Window
    {
        private readonly StackPanel _fields = new();
        private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        private readonly TextBlock _error = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
        private readonly CancellationTokenSource _life = new();

        public Form(MainWindow parent, string title)
        {
            Title = title;
            Owner = parent;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Style = (Style)Application.Current.FindResource(typeof(Window));
            Width = 474;
            MaxHeight = Math.Min(SystemParameters.WorkArea.Height - 40, 780);
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            var body = new DockPanel { Margin = new(24) };
            var heading = parent.Text(title, "Subhead");
            DockPanel.SetDock(heading, Dock.Top);
            body.Children.Add(heading);
            _actions.Margin = new(0, 18, 0, 0);
            DockPanel.SetDock(_actions, Dock.Bottom);
            _actions.Children.Add(new Button { Content = "Cancel", IsCancel = true });
            body.Children.Add(_actions);
            DockPanel.SetDock(_error, Dock.Bottom);
            body.Children.Add(_error);
            body.Children.Add(new ScrollViewer { Content = _fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = body;
            Closed += (_, _) => _life.Cancel();
        }

        public void Add(string label, Control control)
        {
            if (label != "")
            {
                _fields.Children.Add(new TextBlock { Text = label, Margin = new(0, 12, 0, 5) });
                AutomationProperties.SetName(control, label);
            }
            _fields.Children.Add(control);
        }

        public TextBox Field(string label, string value)
        {
            var field = new TextBox { Text = value };
            Add(label, field);
            return field;
        }

        public void Note(string text) => _fields.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Margin = new(0, 12, 0, 0),
            Style = (Style)FindResource("Hint")
        });

        public void Extra(string title, Action click)
        {
            var extra = new Button { Content = title, Margin = new(0, 0, 8, 0), Style = (Style)FindResource("Quiet") };
            extra.Click += (_, _) => click();
            _actions.Children.Insert(0, extra);
        }

        public void Submit(string title, Func<CancellationToken, Task> action)
        {
            var ok = new Button { Content = title, Style = (Style)FindResource("Primary"), IsDefault = true, Margin = new(8, 0, 0, 0) };
            _actions.Children.Add(ok);
            ok.Click += async (_, _) =>
            {
                _fields.IsEnabled = _actions.IsEnabled = false;
                _error.Text = "";
                ok.Content = "Working…";
                try
                {
                    await action(_life.Token);
                    if (!_life.IsCancellationRequested) DialogResult = true;
                }
                catch (Exception ex)
                {
                    _error.Text = Explain(ex);
                    ok.Content = title;
                    _fields.IsEnabled = _actions.IsEnabled = true;
                }
            };
        }
    }

    private void AccountClick(object sender, RoutedEventArgs e)
    {
        if (_session == null || _expired) SignIn();
        else EditProfile();
    }

    private bool CanSwitch() => (!_unsaved || Persist()) && CanReset();

    private void SignIn()
    {
        if (!CanSwitch()) return;
        var form = new Form(this, "Student account");
        form.Note("Use your account at fp.vordenker.work. Each account has a separate planner on this PC. Sign out to return to your local tasks.");
        var email = form.Field("Email", _data.Account?.Student.Email ?? "");
        var password = new PasswordBox { MinHeight = 36, Padding = new(8, 5, 8, 5) };
        form.Add("Password", password);
        var register = new CheckBox { Content = "Create a new account (8+ characters)", Margin = new(0, 14, 0, 0) };
        form.Add("", register);
        form.Note("Your sign-in is saved for this Windows user until you sign out.");
        if (_session != null) form.Extra("Sign out", () => SignOut(form));
        form.Submit("Continue", async ct =>
        {
            if (!email.Text.Contains('@') || password.Password.Length < (register.IsChecked == true ? 8 : 1))
                throw new InvalidOperationException("Enter an email address and password.");
            var session = await _api.Authenticate(email.Text.Trim(), password.Password, register.IsChecked == true, ct);
            var snapshot = await _api.Pull(session, ct);
            ct.ThrowIfCancellationRequested();
            var data = Store.Load(session);
            data.Account = snapshot;
            Store.Save(session, data);
            Store.Remember(session);
            _session = session;
            _data = data;
        });
        if (form.ShowDialog() == true)
        {
            ShowWorkspace();
            if (_data.Account!.Context.RawInput.Count == 0) EditProfile();
        }
    }

    private void SignOut(Form form)
    {
        if (!CanSwitch()) return;
        try
        {
            var local = Store.Load(null);
            Store.Remember(null);
            _session = null;
            _data = local;
            form.Close();
            ShowWorkspace();
        }
        catch (Exception ex) { Report(ex); }
    }

    private void EditProfile()
    {
        if (_data.Account is not { } original || _session is not { } session) return;
        var profile = Profile.From(original);
        var form = new Form(this, "Academic profile");
        form.Note(original.Student.Email + "  ·  Shared across your devices");
        var name = form.Field("Full name", profile.Name);
        var major = form.Field("Major", profile.Major);
        var year = new ComboBox { ItemsSource = Enumerable.Range(1, 8), SelectedItem = profile.Year };
        form.Add("Year of study", year);
        var role = form.Field("Target role", profile.Role);
        var skills = form.Field("Skills, separated by commas", profile.Skills);
        var courses = form.Field("Current courses, separated by commas", profile.Courses);
        form.Note("Save your profile, then generate a new study plan in Roadmap.");
        form.Extra("Sign out", () => SignOut(form));
        form.Submit("Save profile", async ct =>
        {
            if (name.Text.Trim() == "" || major.Text.Trim() == "" || year.SelectedItem is not int selected)
                throw new InvalidOperationException("Enter your name, major and year of study.");
            var updated = new Profile(name.Text.Trim(), major.Text.Trim(), selected, role.Text.Trim(), skills.Text.Trim(), courses.Text.Trim());
            try
            {
                var snapshot = await _api.SaveProfile(session, original, updated, ct);
                ct.ThrowIfCancellationRequested();
                _data.Account = snapshot;
            }
            catch (ExpiredSession) { _expired = true; AccountLabel.Text = "Reconnect"; throw; }
        });
        if (form.ShowDialog() == true)
        {
            AccountLabel.Text = _data.Account!.Student.Name;
            if (Persist()) Notify("Profile saved. Generate a plan in Roadmap when you're ready.");
            RenderPlan();
            RenderJobs();
        }
    }
}
