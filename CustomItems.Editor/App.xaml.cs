using System.IO;
using System.Windows;

namespace CustomItems.Editor;

public partial class App : Application
{
    public App()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            try
            {
                var logPath = Path.Combine(AppContext.BaseDirectory, "editor_error.log");
                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}\n\n");
            }
            catch { }
            MessageBox.Show($"发生异常:\n{e.Exception.GetType().Name}: {e.Exception.Message}\n\n详细信息已写入 editor_error.log", "Custom Items Maker — 错误", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };
    }
}
