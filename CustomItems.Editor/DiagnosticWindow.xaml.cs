using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using CustomItems.Shared.Models;
using Microsoft.Win32;

namespace CustomItems.Editor;

public partial class DiagnosticWindow : Window
{
    private readonly LocalModStore _store;
    private readonly OfflineCatalog _catalog;
    private readonly bool _isEnglish;
    private string _latestServerLogDir = string.Empty;

    public DiagnosticWindow(LocalModStore store, OfflineCatalog catalog, bool isEnglish)
    {
        InitializeComponent();
        _store = store;
        _catalog = catalog;
        _isEnglish = isEnglish;

        ApplyLabels();
        LoadAllDiagnostics();
    }

    private void ApplyLabels()
    {
        Title = _isEnglish ? "Logs & Diagnostics" : "日志与诊断";
        TxtTitle.Text = _isEnglish ? "LOGS & DIAGNOSTICS" : "日志与诊断 (Logs & Diagnostics)";
        ChkFilterRelevant.Content = _isEnglish
            ? "Show only CustomItems / AkameKaga / Errors & Warnings"
            : "仅显示 CustomItems / AkameKaga / 错误与警告";
        TabEnv.Header = _isEnglish ? "Environment" : "环境与路径检测";
        TabServer.Header = _isEnglish ? "Server Log (SPT)" : "服务端日志 (SPT)";
        TabClient.Header = _isEnglish ? "Client Log (BepInEx)" : "客户端日志 (BepInEx)";
        TabEditor.Header = _isEnglish ? "Editor Log (Maker)" : "编辑器日志 (Maker)";
        BtnOpenLogs.Content = _isEnglish ? "Open Logs Folder" : "打开日志目录";
        BtnRefresh.Content = _isEnglish ? "Refresh" : "刷新";
        BtnCopy.Content = _isEnglish ? "Copy Report" : "复制诊断报告";
        BtnExport.Content = _isEnglish ? "Export .txt" : "导出 .txt";
    }

    private void LoadAllDiagnostics()
    {
        bool onlyRelevant = ChkFilterRelevant.IsChecked == true;
        int issueCount = 0;

        // 1. Environment & Path Health Check
        var env = new StringBuilder();
        var sptRoot = _store.SptRoot;
        var modRoot = _store.ModRoot;
        var dbItemsPath = Path.Combine(_catalog.ResolvedDatabaseDir, "templates", "items.json");
        var serverDllPath = Path.Combine(modRoot, "CustomItems.Server.dll");
        var clientDir = Path.Combine(sptRoot, "BepInEx", "plugins", "CustomItemsFramework");
        var itemsFiles = Directory.Exists(_store.ItemsDir)
            ? Directory.GetFiles(_store.ItemsDir, "*.json", SearchOption.AllDirectories).Length
            : -1;

        void Check(string label, bool ok, string detail = "")
        {
            if (!ok) issueCount++;
            env.AppendLine($"[{(ok ? "OK" : "ERR")}] {label}{(string.IsNullOrEmpty(detail) ? "" : " — " + detail)}");
        }

        env.AppendLine($"=== Custom Items Framework v{SchemaConstants.FrameworkVersion} Diagnostics ({DateTime.Now:yyyy-MM-dd HH:mm:ss}) ===");
        env.AppendLine($"AppBaseDir : {AppContext.BaseDirectory}");
        env.AppendLine($"WorkingDir : {Environment.CurrentDirectory}");
        env.AppendLine($"SptRoot    : {sptRoot}");
        env.AppendLine($"ModRoot    : {modRoot}");
        env.AppendLine($"DB Dir     : {_catalog.ResolvedDatabaseDir}");
        env.AppendLine();

        Check("Mod directory exists", Directory.Exists(modRoot), modRoot);
        Check("items/ folder exists", Directory.Exists(_store.ItemsDir), $"{Math.Max(0, itemsFiles)} JSON file(s)");
        Check("CustomItems.Server.dll", File.Exists(serverDllPath), serverDllPath);
        Check("BepInEx plugin folder", Directory.Exists(clientDir), clientDir);
        Check("Vanilla items.json", File.Exists(dbItemsPath), dbItemsPath);
        Check("Vanilla catalog loaded", _catalog.TotalItemCount > 0, $"{_catalog.TotalItemCount} item(s)");

        if (!string.IsNullOrEmpty(_catalog.LastError))
        {
            issueCount++;
            env.AppendLine();
            env.AppendLine("--- Vanilla Catalog Error ---");
            env.AppendLine(_catalog.LastError);
        }

        if (_store.LastLoadErrors.Count > 0)
        {
            issueCount += _store.LastLoadErrors.Count;
            env.AppendLine();
            env.AppendLine($"--- Custom Item Load Errors ({_store.LastLoadErrors.Count}) ---");
            foreach (var err in _store.LastLoadErrors)
                env.AppendLine("  * " + err);
        }

        TxtEnvReport.Text = env.ToString();

        // 2. Server Log (SPT 5.0: SPT_Runtime/user/logs/spt/spt*.log)
        var serverLogCandidates = new[]
        {
            Path.Combine(sptRoot, "SPT_Runtime", "user", "logs", "spt"),
            Path.Combine(sptRoot, "SPT", "user", "logs", "spt"),
            Path.Combine(sptRoot, "SPT_Runtime", "user", "logs"),
            Path.Combine(sptRoot, "user", "logs", "spt")
        };
        string? latestServerLog = null;
        foreach (var dir in serverLogCandidates)
        {
            if (!Directory.Exists(dir)) continue;
            var file = Directory.EnumerateFiles(dir, "*.log", SearchOption.TopDirectoryOnly)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (file != null)
            {
                latestServerLog = file;
                _latestServerLogDir = dir;
                break;
            }
        }
        TxtServerLog.Text = latestServerLog != null
            ? ReadLogTailFiltered(latestServerLog, onlyRelevant)
            : (_isEnglish ? "No SPT server log found." : "未找到 SPT 服务端日志文件。");

        // 3. Client Log (BepInEx/LogOutput.log)
        var bepLog = Path.Combine(sptRoot, "BepInEx", "LogOutput.log");
        TxtClientLog.Text = File.Exists(bepLog)
            ? ReadLogTailFiltered(bepLog, onlyRelevant)
            : (_isEnglish ? $"BepInEx log not found:\n{bepLog}" : $"未找到 BepInEx 日志文件:\n{bepLog}");

        // 4. Editor Log (editor_error.log)
        var edLogPath = Path.Combine(AppContext.BaseDirectory, "editor_error.log");
        var edSb = new StringBuilder();
        if (File.Exists(edLogPath))
        {
            edSb.AppendLine($"=== {edLogPath} ===");
            edSb.AppendLine(ReadAllShared(edLogPath));
        }
        else
        {
            edSb.AppendLine(_isEnglish ? "No editor_error.log found (no uncaught crashes recorded)." : "暂无 editor_error.log（未记录到未捕获崩溃）。");
        }
        if (_store.LastLoadErrors.Count > 0)
        {
            edSb.AppendLine();
            edSb.AppendLine("=== In-Memory Item Load Errors ===");
            foreach (var e in _store.LastLoadErrors) edSb.AppendLine(e);
        }
        TxtEditorLog.Text = edSb.ToString();

        TxtBadge.Text = issueCount > 0
            ? (_isEnglish ? $"• {issueCount} issue(s) detected" : $"• 检测到 {issueCount} 项异常")
            : (_isEnglish ? "• Healthy" : "• 状态正常");
        TxtBadge.Foreground = issueCount > 0
            ? System.Windows.Media.Brushes.IndianRed
            : System.Windows.Media.Brushes.LightGreen;

        TxtSummary.Text = _isEnglish
            ? $"Vanilla: {_catalog.TotalItemCount} | Errors: {issueCount}"
            : $"原版库: {_catalog.TotalItemCount} 项 | 异常: {issueCount} 项";
    }

    private string ReadLogTailFiltered(string path, bool onlyRelevant)
    {
        try
        {
            var content = ReadAllShared(path);
            var lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            IEnumerable<string> selected;
            if (onlyRelevant)
            {
                selected = lines.Where(l =>
                    l.Contains("CustomItems", StringComparison.OrdinalIgnoreCase) ||
                    l.Contains("AkameKaga", StringComparison.OrdinalIgnoreCase) ||
                    l.Contains("[Error", StringComparison.OrdinalIgnoreCase) ||
                    l.Contains("ERROR", StringComparison.OrdinalIgnoreCase) ||
                    l.Contains("Exception", StringComparison.OrdinalIgnoreCase) ||
                    l.Contains("FATAL", StringComparison.OrdinalIgnoreCase) ||
                    l.Contains("[Warn", StringComparison.OrdinalIgnoreCase));
                var list = selected.ToList();
                if (list.Count == 0)
                    return $"=== {path} ===\n" + (_isEnglish ? "(No matching CustomItems / Error lines found.)" : "（未筛选到 CustomItems / 错误警告相关日志。）");
                selected = list.TakeLast(400);
            }
            else
            {
                selected = lines.TakeLast(300);
            }
            return $"=== {path} (Last updated: {File.GetLastWriteTime(path):yyyy-MM-dd HH:mm:ss}) ===\n" + string.Join(Environment.NewLine, selected);
        }
        catch (Exception ex)
        {
            return $"Failed to read {path}: {ex.Message}";
        }
    }

    private static string ReadAllShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return sr.ReadToEnd();
    }

    private string BuildFullReportText()
    {
        var sb = new StringBuilder();
        sb.AppendLine(TxtEnvReport.Text);
        sb.AppendLine();
        sb.AppendLine("==================== SERVER LOG ====================");
        sb.AppendLine(TxtServerLog.Text);
        sb.AppendLine();
        sb.AppendLine("==================== CLIENT LOG ====================");
        sb.AppendLine(TxtClientLog.Text);
        sb.AppendLine();
        sb.AppendLine("==================== EDITOR LOG ====================");
        sb.AppendLine(TxtEditorLog.Text);
        return sb.ToString();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) LoadAllDiagnostics();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        LoadAllDiagnostics();
        TxtStatus.Text = _isEnglish ? "Refreshed." : "已刷新日志。";
    }

    private void CopyReport_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(BuildFullReportText());
            TxtStatus.Text = _isEnglish ? "Copied diagnostics to clipboard." : "已复制诊断报告到剪贴板，可直接粘贴发送。";
        }
        catch (Exception ex)
        {
            TxtStatus.Text = ex.Message;
        }
    }

    private void ExportReport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Text Report (*.txt)|*.txt",
            FileName = $"CustomItems_Diagnostics_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
        };
        if (dlg.ShowDialog() == true)
        {
            File.WriteAllText(dlg.FileName, BuildFullReportText(), Encoding.UTF8);
            TxtStatus.Text = _isEnglish ? $"Saved: {dlg.FileName}" : $"已导出：{dlg.FileName}";
        }
    }

    private void OpenLogsFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = !string.IsNullOrEmpty(_latestServerLogDir) && Directory.Exists(_latestServerLogDir)
            ? _latestServerLogDir
            : Path.Combine(_store.SptRoot, "SPT_Runtime", "user", "logs");
        if (!Directory.Exists(dir)) dir = AppContext.BaseDirectory;
        try { Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true }); } catch { }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
