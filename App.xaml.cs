using System.Windows;

namespace Fieldwork;

public partial class App : Application
{
    private System.Threading.Mutex? _lock;
    protected override void OnStartup(StartupEventArgs e)
    {
        _lock = new(true, @"Local\Fieldwork-" + Environment.UserName, out bool first);
        if (!first)
        {
            MessageBox.Show("Fieldwork is already open.", "Fieldwork");
            Shutdown();
            return;
        }
        base.OnStartup(e);
    }
}
