using System.ComponentModel;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Fieldwork;

public partial class MainWindow : Window
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("https://fp.vordenker.work/api/v1/"),
        Timeout = TimeSpan.FromSeconds(18)
    };
    private readonly Api _api = new(Client);
    private Workspace _data = new();
    private Session? _session;
    private CancellationTokenSource _lifetime = new();
    private bool _ready;
    private bool _expired;
    private bool _unsaved;

    public MainWindow()
    {
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 12);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 12);
        Duration.ItemsSource = new[] { "10 min", "15 min", "25 min", "30 min", "45 min", "60 min", "90 min", "120 min" };
        Duration.SelectedIndex = 2;
        Intervals.ItemsSource = new[] { "5 min", "15 min", "25 min", "45 min", "60 min" };
        Intervals.SelectedIndex = 2;
        Filter.ItemsSource = new[] { "All roles", "Open", "Saved", "Applied" };
        Filter.SelectedIndex = 0;
        _ticker.Tick += Tick;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_ready) return;
        try
        {
            _session = Store.Restore();
            _data = Store.Load(_session);
            if (_session != null && _data.Account?.Student.Id != _session.StudentId)
                throw new JsonException();
        }
        catch (Exception)
        {
            MessageBox.Show(this, "Could not open your saved workspace. Fieldwork will close to avoid overwriting it. Check %LOCALAPPDATA%\\Fieldwork.", "Fieldwork");
            Close();
            return;
        }
        _ready = true;
        ShowWorkspace();
    }

    private void ShowWorkspace()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        _lifetime = new();
        _expired = _jobsBusy = _planBusy = _checkedJobs = false;
        _picked = null;
        Banner.Visibility = Visibility.Collapsed;
        AccountLabel.Text = _data.Account?.Student.Name ?? "Sign in";
        AccountButton.ToolTip = _data.Account?.Student.Email ?? "Connect your student account";
        _date = Today;
        QuickAdd.Clear();
        Search.Clear();
        Filter.SelectedIndex = 0;
        ResetTimer();
        WeekTab.IsChecked = true;
        RenderWeek();
        RenderPlan();
        RenderJobs();
        if (_session != null) _ = LoadPlan(false);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_unsaved && !Persist() && !Confirm("Close without saving?", "Recent changes could not be saved to this PC."))
        {
            e.Cancel = true;
            return;
        }
        _ticker.Stop();
        _lifetime.Cancel();
    }

    private bool Persist()
    {
        try
        {
            Store.Save(_session, _data);
            _unsaved = false;
            return true;
        }
        catch
        {
            _unsaved = true;
            Notify("Changes could not be saved. Check available disk space and folder permissions.");
            return false;
        }
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        WeekPage.Visibility = sender == WeekTab ? Visibility.Visible : Visibility.Collapsed;
        PlanPage.Visibility = sender == PlanTab ? Visibility.Visible : Visibility.Collapsed;
        JobsPage.Visibility = sender == JobsTab ? Visibility.Visible : Visibility.Collapsed;
        if (sender == JobsTab && !_checkedJobs) _ = LoadJobs();
        if (sender == WeekTab) RenderWeek();
    }

    private void OpenPlan(object sender, RoutedEventArgs e)
    {
        if (_session == null) SignIn();
        if (_session != null) PlanTab.IsChecked = true;
    }

    private void Shortcut(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.D1: WeekTab.IsChecked = true; break;
            case Key.D2: PlanTab.IsChecked = true; break;
            case Key.D3: JobsTab.IsChecked = true; break;
            case Key.N: WeekTab.IsChecked = true; QuickAdd.Focus(); break;
            case Key.F: JobsTab.IsChecked = true; Search.Focus(); Search.SelectAll(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Dismiss(object sender, RoutedEventArgs e) => Banner.Visibility = Visibility.Collapsed;
    private void Notify(string message)
    {
        Message.Text = message;
        Banner.Visibility = Visibility.Visible;
    }

    private static string Explain(Exception e) => e switch
    {
        HttpRequestException => "Can't reach the server. Check your connection and refresh.",
        OperationCanceledException => "The request timed out. Refresh to check the latest state.",
        ExpiredSession or InvalidOperationException => e.Message,
        JsonException => "Unexpected response from the server. Refresh to try again.",
        _ => "Could not finish this action. Check your connection and local storage."
    };

    private void Report(Exception e)
    {
        if (e is ExpiredSession)
        {
            _expired = true;
            AccountLabel.Text = "Reconnect";
        }
        Notify(Explain(e));
    }

    private bool Confirm(string title, string question) => MessageBox.Show(this, question, title,
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private Style Theme(string name) => (Style)FindResource(name);
    private Brush Colour(string name) => (Brush)FindResource(name);

    private TextBlock Text(string? content, string? style = null, double top = 0) => new()
    {
        Text = content ?? "", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0),
        Style = style == null ? null : Theme(style), VerticalAlignment = VerticalAlignment.Center
    };

    private Button ActionButton(string label, RoutedEventHandler handler, string? style = null)
    {
        var button = new Button { Content = label };
        if (style != null) button.Style = Theme(style);
        button.Click += handler;
        return button;
    }

    private Border Card(UIElement content) => new()
    {
        Style = Theme("Card"), Child = content, Margin = new Thickness(0, 0, 0, 10)
    };

    private static void Right(DockPanel panel, UIElement element)
    {
        DockPanel.SetDock(element, Dock.Right);
        panel.Children.Add(element);
    }
}
