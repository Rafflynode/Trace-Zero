using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using LNX.Models;
using LNX.Services;

namespace LNX;

public partial class MainWindow : Window
{
    private const int GWL_STYLE = -16;
    private const int WS_MAXIMIZEBOX = 0x00010000;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private readonly ObservableCollection<CleanupOption> _cleanupOptions = [];
    private readonly ObservableCollection<SystemFolderItem> _systemFolders = [];
    private readonly ObservableCollection<SteamAccountItem> _steamAccounts = [];
    private readonly ObservableCollection<DataUsageAppItem> _dataUsageApps = [];
    private List<DataUsageAppItem> _allDataUsageApps = [];
    private readonly ObservableCollection<string> _autoClearFiles = [];

    private AppSettingsData _appSettings = new();
    private TrayService? _trayService;
    private bool _isExiting;
    private bool _trayBalloonShown;
    private string _selectedBrowserTag = "All";
    private BrowserHistoryMode _historyMode = BrowserHistoryMode.All;
    private bool _isInitializing = true;

    private static readonly SolidColorBrush RedBrush = MakeBrush("#EF4444");
    private static readonly SolidColorBrush GreenBrush = MakeBrush("#22C55E");
    private static readonly SolidColorBrush YellowBrush = MakeBrush("#F59E0B");

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;

        InitCleanupOptions();
        InitSystemFolders();
        SteamAccountsControl.ItemsSource = _steamAccounts;
        DataUsingControl.ItemsSource = _dataUsageApps;
        AutoClearFilesListBox.ItemsSource = _autoClearFiles;
        LoadAppSettingsIntoUi();

        _trayService = new TrayService(_appSettings.AutoClearEnabled);
        _trayService.OpenRequested += () => Dispatcher.Invoke(() =>
        {
            Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
        });
        _trayService.AutoClearToggled += enabled => Dispatcher.Invoke(() =>
        {
            SetAutoClearEnabled(enabled);
        });
        _trayService.ExitRequested += () => Dispatcher.Invoke(() =>
        {
            _isExiting = true;
            _trayService?.Dispose();
            Application.Current.Shutdown();
        });

        ApplyLocalization();
        RefreshStatusBadges();
        RefreshSystemToggles();
        RefreshDetectedBrowsers();
        RefreshDrives();
        _ = RefreshSteamAccountsAsync();

        _isInitializing = false;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int style = GetWindowLong(hwnd, GWL_STYLE);
        SetWindowLong(hwnd, GWL_STYLE, style & ~WS_MAXIMIZEBOX);
    }

    private void InitCleanupOptions()
    {
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.ExecutedProgramsList, IsEnabled = true });
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.Shellbags, IsEnabled = true });
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.BrowserHistory, IsEnabled = true });
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.FullBrowserClear, IsEnabled = false });
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.LastActivityView, IsEnabled = true });
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.CliAndRunHistory, IsEnabled = true });
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.Notifications, IsEnabled = true });
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.WindowsTimeline, IsEnabled = true });
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.DnsCache, IsEnabled = true });
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.UsnJournal, RequiresAdmin = true, IsEnabled = false });
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.ShadowCopies, RequiresAdmin = true, IsEnabled = false });
        _cleanupOptions.Add(new CleanupOption { Category = CleanupCategory.Srum, RequiresAdmin = true, IsEnabled = false });

        CleanupCardsControl.ItemsSource = _cleanupOptions;
    }

    private void InitSystemFolders()
    {
        _systemFolders.Clear();
        foreach (var item in SystemFoldersService.CreateDefaultItems())
            _systemFolders.Add(item);

        SystemFoldersControl.ItemsSource = _systemFolders;
    }

    private void ApplyLocalization()
    {
        bool isAdmin = CleanerService.IsAdministrator();

        NavCleanup.Content = Loc.T("Очистка", "Cleanup");
        NavSystemFolders.Content = Loc.T("Системные папки", "System folders");
        NavDisks.Content = Loc.T("Диски", "Disks");
        NavSteam.Content = "Steam";
        NavTest.Content = "Test";
        NavDataUsing.Content = Loc.T("Использование данных", "Data usage");
        DataUsingHeaderTitle.Text = Loc.T("Использование данных", "Data usage");
        NavSettings.Content = Loc.T("Настройки", "Settings");
        NavAbout.Content = Loc.T("О программе", "About");

        CleanupHeaderTitle.Text = Loc.T("Очистка", "Cleanup");
        CleanButton.Content = Loc.T("Очистить", "Clean");
        LogTitleText.Text = Loc.T("Журнал", "Log");
        ClearLogButton.Content = Loc.T("Очистить", "Clear");

        SystemFoldersHeaderTitle.Text = Loc.T("Системные папки", "System folders");
        CleanSystemFoldersButton.Content = Loc.T("Очистить", "Clean");

        DisksHeaderTitle.Text = Loc.T("Диски", "Disks");
        RefreshDrivesButton.Content = Loc.T("Обновить", "Refresh");
        CleanUsbHistoryButton.Content = Loc.T("Очистить USB-историю", "Clean USB History");
        RestartExplorerCheckBox.Content = Loc.T(
            "Перезапускать Проводник для мгновенного скрытия/раскрытия",
            "Restart Explorer for instant hide/unhide");

        RefreshSteamButton.Content = Loc.T("Обновить", "Refresh");
        CleanSteamButton.Content = Loc.T("Очистить", "Clean");
        SteamEmptyText.Text = Loc.T("Аккаунты Steam не найдены.", "No Steam accounts found.");

        SettingsHeaderTitle.Text = Loc.T("Настройки", "Settings");

        ClipboardTitle.Text = Loc.T("Буфер обмена", "Clipboard");
        ClearClipboardButton.Content = Loc.T("Очистить буфер", "Clear Clipboard");

        ThemeLabel.Text = Loc.T("Тема оформления", "Theme");
        ThemeSystemItem.Content = Loc.T("Системная", "System");
        ThemeLightItem.Content = Loc.T("Светлая", "Light");
        ThemeDarkItem.Content = Loc.T("Тёмная", "Dark");

        BrowserLabel.Text = Loc.T("Браузер", "Browser");
        BrowserAllItem.Content = Loc.T("Все браузеры", "All Browsers");

        HistoryModeLabel.Text = Loc.T("Режим очистки History", "History Cleanup Mode");
        HistoryAllItem.Content = Loc.T("Всё (история + загрузки)", "All (history + downloads)");
        HistoryVisitsItem.Content = Loc.T("Только история посещений", "History only");
        HistoryDownloadsItem.Content = Loc.T("Только история загрузок", "Downloads only");

        DisableRecentTitle.Text = Loc.T("Отключить Recent", "Disable Recent");
        DisablePrefetchTitle.Text = Loc.T("Отключить Prefetch и SysMain", "Disable Prefetch & SysMain");
        DisablePrefetchDesc.Text = Loc.T("EnablePrefetcher=0 (нужны права администратора)",
                                         "EnablePrefetcher=0 (administrator required)");

        ElevateButton.Content = Loc.T("Запуск от админа", "Run as Admin");
        RightsLabelPrefix.Text = Loc.T("Права: ", "Rights: ");

        AboutHeaderTitle.Text = Loc.T("О программе", "About");
        AboutVersionLabel.Text = Loc.T("Версия:", "Version:");
        AboutCreatorLabel.Text = Loc.T("Создатель:", "Creator:");
        AboutRepoLabel.Text = Loc.T("GitHub репозиторий:", "GitHub repository:");

        TestLogsDeleteButton.Content = Loc.T("Удалить", "Delete");
        TestEventsDeleteButton.Content = Loc.T("Удалить", "Delete");
        TestInterfileDeleteButton.Content = Loc.T("Удалить", "Delete");
        RefreshDataUsingButton.Content = Loc.T("Обновить", "Refresh");
        DeleteDataUsingButton.Content = Loc.T("Удалить выбранные", "Delete selected");
        BusyTitleText.Text = Loc.T("Очистка журналов событий...", "Cleaning Event Logs...");
        BusyDescText.Text = Loc.T(
            "Идёт обработка и удаление журналов Windows. Пожалуйста, подождите от 15 секунд до 5 минут.",
            "Processing and deleting Windows event logs. Please wait 15 seconds to 5 minutes.");
        SaveLogsTitle.Text = "Save logs";
        SaveLogsDesc.Text = Loc.T(
            "Сохранять журнал удалений в C:\\Traze\\Logs.txt",
            "Save deletion logs to C:\\Traze\\Logs.txt (unlock with Beta code in About).");
        FullBrowserCookiesTitle.Text = Loc.T(
            "Удалять Cookies в Full Browser Clear",
            "Delete Cookies in Full Browser Clear");
        FullBrowserCookiesDesc.Text = Loc.T(
            "Если выключить, авторизация на сайтах сохранится.",
            "When disabled, site logins are preserved.");
        BetaCodeLabel.Text = Loc.T("Beta-код:", "Beta code:");
        ActivateBetaButton.Content = Loc.T("Активировать", "Activate");
        RefreshBetaUiState();
        TestEventsDesc.Text = Loc.T(
            "Очистка журналов событий Windows (C:\\Windows\\System32\\winevt\\Logs / eventvwr.msc).",
            "Clears Windows Event Logs (C:\\Windows\\System32\\winevt\\Logs / eventvwr.msc).");
        TestInterfileDesc.Text = Loc.T(
            "Удаление записей ActivitiesCache.db за период, выбранный в Настройках.",
            "Deletes ActivitiesCache.db entries for the time window selected in Settings.");
        InterfileSearchCheckBox.Content = Loc.T(
            "Кэш индексации Windows Search (Windows.edb / Windows.db)",
            "Windows Search Index Cache (Windows.edb / Windows.db)");
        InterfileSettingsTitle.Text = Loc.T(
            "Interfile — период очистки Timeline",
            "Interfile — Timeline cleanup window");
        InterfileSettingsDesc.Text = Loc.T(
            "За какой последний период удалять записи из ActivitiesCache.db",
            "How far back to delete entries from ActivitiesCache.db");
        Interfile1hItem.Content = Loc.T("За последний 1 час", "Last 1 hour");
        Interfile12hItem.Content = Loc.T("За последние 12 часов", "Last 12 hours");
        Interfile1dItem.Content = Loc.T("За последний 1 день", "Last 1 day");
        Interfile2dItem.Content = Loc.T("За последние 2 дня", "Last 2 days");
        Interfile1wItem.Content = Loc.T("За последнюю 1 неделю", "Last 1 week");
        AutoClearTitle.Text = "AutoClear";
        AutoClearDesc.Text = Loc.T(
            "При открытии папки в Проводнике содержимое указанных файлов стирается, а сам файл остаётся. Работает в фоне даже после закрытия окна.",
            "When opening a folder in Explorer, contents of listed files are wiped while keeping the file. Runs in background even after closing the window.");
        AddAutoClearFileButton.Content = Loc.T("Добавить файл", "Add file");
        RemoveAutoClearFileButton.Content = Loc.T("Удалить выбранный", "Remove selected");
        UpdateTestLogsLabels();
        RefreshAutoClearStatus();
        _trayService?.UpdateLocalization();

        foreach (var f in _systemFolders)
        {
            f.Title = f.Kind switch
            {
                SystemFolderKind.Prefetch => "Prefetch",
                SystemFolderKind.Recent => "Recent",
                SystemFolderKind.CrashDumps => "CrashDumps",
                SystemFolderKind.Downloads => Loc.T("Загрузки", "Downloads"),
                SystemFolderKind.Temp => "Temp",
                SystemFolderKind.ReportArchive => "ReportArchive",
                _ => f.Kind.ToString()
            };
            if (string.IsNullOrEmpty(f.StatusText) || f.StatusText is "Готов" or "Ready")
                f.StatusText = Loc.T("Готов", "Ready");
        }

        foreach (var opt in _cleanupOptions)
        {
            switch (opt.Category)
            {
                case CleanupCategory.ExecutedProgramsList:
                    opt.Title = "ExecutedProgramsList";
                    opt.IconGlyph = "\uE756";
                    opt.Description = Loc.T(
                        "Очистка следов запуска EXE: UserAssist, MUICache, AppCompatFlags, RunMRU и BAM.",
                        "Clears executed app traces: UserAssist, MUICache, AppCompatFlags, RunMRU & BAM.");
                    break;
                case CleanupCategory.Shellbags:
                    opt.Title = "Shellbags";
                    opt.IconGlyph = "\uE8B7";
                    opt.Description = Loc.T(
                        "Удаление кэша открытых и удалённых папок Проводника (BagMRU / Bags).",
                        "Removes cached Explorer folder & deleted path history (BagMRU / Bags).");
                    break;
                case CleanupCategory.Recent:
                    opt.Title = "Recent";
                    opt.IconGlyph = "\uE823";
                    opt.Description = Loc.T(
                        "Очистка недавних файлов, Jump Lists и ветки RecentDocs.",
                        "Deletes recent file shortcuts, Jump Lists and RecentDocs.");
                    break;
                case CleanupCategory.Prefetch:
                    opt.Title = "Prefetch";
                    opt.IconGlyph = "\uE9D9";
                    opt.Description = Loc.T(
                        "Удаление .pf файлов предзагрузки из C:\\Windows\\Prefetch.",
                        "Removes .pf prefetch files from C:\\Windows\\Prefetch.");
                    break;
                case CleanupCategory.BrowserHistory:
                    opt.Title = "History";
                    opt.IconGlyph = "\uE774";
                    opt.Description = Loc.T(
                        "Удаление истории посещений и/или загрузок выбранного браузера.",
                        "Clears browsing history and/or downloads of selected browser.");
                    break;
                case CleanupCategory.FullBrowserClear:
                    opt.Title = "Full Browser Clear";
                    opt.IconGlyph = "\uE774";
                    opt.Description = Loc.T(
                        "Полная очистка браузера: история, кэш, cookies, сессии и автозаполнение.",
                        "Full browser wipe: history, cache, cookies, sessions & autofill.");
                    break;
                case CleanupCategory.LastActivityView:
                    opt.Title = "LastActivityView";
                    opt.IconGlyph = "\uE81C";
                    opt.Description = Loc.T(
                        "Следы игр и программ: FeatureUsage, Direct3D, MRU, Recent, WER и EventLog.",
                        "Game & app traces: FeatureUsage, Direct3D, MRU, Recent, WER & EventLog.");
                    break;
                case CleanupCategory.CliAndRunHistory:
                    opt.Title = "PS / CMD / Win+R";
                    opt.IconGlyph = "\uE756";
                    opt.Description = Loc.T(
                        "История PowerShell (PSReadLine) и подсказки Win+R (\\\\, RunMRU, TypedPaths).",
                        "PowerShell (PSReadLine) history & Win+R hints (\\\\, RunMRU, TypedPaths).");
                    break;
                case CleanupCategory.Notifications:
                    opt.Title = Loc.T("Уведомления", "Notifications");
                    opt.IconGlyph = "\uEA8F";
                    opt.Description = Loc.T(
                        "Очистка базы Центра уведомлений Windows (wpndatabase.db).",
                        "Clears Windows Action Center notification database (wpndatabase.db).");
                    break;
                case CleanupCategory.WindowsTimeline:
                    opt.Title = "Windows Timeline";
                    opt.IconGlyph = "\uE81C";
                    opt.Description = Loc.T(
                        "Удаление базы активности и открытых окон (ActivitiesCache.db).",
                        "Removes Windows Timeline activity database (ActivitiesCache.db).");
                    break;
                case CleanupCategory.DnsCache:
                    opt.Title = "DNS Cache";
                    opt.IconGlyph = "\uE968";
                    opt.Description = Loc.T(
                        "Сброс кэша DNS-резолвера Windows (истории доменов).",
                        "Flushes Windows DNS resolver cache (recent domains).");
                    break;
                case CleanupCategory.UsnJournal:
                    opt.Title = "USN Journal";
                    opt.IconGlyph = "\uEDA2";
                    opt.Description = Loc.T(
                        "Удаление NTFS USN-журнала файловых операций на локальных дисках.",
                        "Deletes NTFS USN change journal on local fixed drives.");
                    break;
                case CleanupCategory.ShadowCopies:
                    opt.Title = "Shadow Copies (VSS)";
                    opt.IconGlyph = "\uE7F1";
                    opt.Description = Loc.T(
                        "Удаление теневых копий томов и старых точек восстановления (vssadmin).",
                        "Deletes Volume Shadow Copies and old restore points (vssadmin).");
                    break;
                case CleanupCategory.Srum:
                    opt.Title = "SRUM";
                    opt.IconGlyph = "\uE9D9";
                    opt.Description = Loc.T(
                        "Очистка базы использования ресурсов и приложений (SRUDB.dat).",
                        "Clears System Resource Usage Monitor database (SRUDB.dat).");
                    break;
                case CleanupCategory.RecycleBin:
                    opt.Title = Loc.T("Корзина", "Recycle Bin");
                    opt.IconGlyph = "\uE74D";
                    opt.Description = Loc.T(
                        "Полная очистка Корзины Windows на всех дисках.",
                        "Empties Windows Recycle Bin across all drives.");
                    break;
            }

            if (string.IsNullOrEmpty(opt.StatusText) || opt.StatusText is "Готов" or "Ready")
                opt.StatusText = Loc.T("Готов", "Ready");

            if (opt.Category is CleanupCategory.BrowserHistory or CleanupCategory.FullBrowserClear)
            {
                opt.ModifierBrush = YellowBrush;
                opt.ModifierTooltip = opt.Category == CleanupCategory.BrowserHistory
                    ? Loc.T("Выберите в Настройках, что удалять (историю, загрузки или всё).",
                            "Choose in Settings what to delete (history, downloads, or all).")
                    : Loc.T("Очистка зависит от браузера, выбранного в Настройках (закроет браузер).",
                            "Depends on the browser selected in Settings (will close browser).");
            }
            else if (opt.RequiresAdmin && !isAdmin)
            {
                opt.ModifierBrush = RedBrush;
                opt.ModifierTooltip = Loc.T(
                    "Необходимо запустить приложение от имени администратора.",
                    "Administrator privileges are required for this module.");
            }
            else
            {
                opt.ModifierBrush = GreenBrush;
                opt.ModifierTooltip = Loc.T(
                    "Доступно для очистки с текущими правами.",
                    "Available with current privileges.");
            }
        }
    }

    private void RefreshStatusBadges()
    {
        bool isAdmin = CleanerService.IsAdministrator();
        if (isAdmin)
        {
            AdminStatusCard.Visibility = Visibility.Collapsed;
            RightsBadgeText.Text = Loc.T("Полные", "Full");
            RightsBadgeText.Foreground = GreenBrush;
        }
        else
        {
            AdminStatusCard.Visibility = Visibility.Visible;
            AdminStatusTitle.Text = Loc.T("Обычные права", "Standard Mode");
            AdminStatusDesc.Text = Loc.T("Prefetch, BAM, USN и VSS требуют админа.",
                                         "Prefetch, BAM, USN & VSS need admin.");
            ElevateButton.Visibility = Visibility.Visible;
            RightsBadgeText.Text = Loc.T("Обычные", "Standard");
            RightsBadgeText.Foreground = RedBrush;
        }

        bool recentDisabled = SystemSettingsService.IsRecentDisabled();
        RecentBadgeText.Text = recentDisabled ? "Disable" : "Enable";
        RecentBadgeText.Foreground = recentDisabled ? RedBrush : GreenBrush;

        bool prefetchDisabled = SystemSettingsService.IsPrefetchDisabled();
        PrefetchBadgeText.Text = prefetchDisabled ? "Disable" : "Enable";
        PrefetchBadgeText.Foreground = prefetchDisabled ? RedBrush : GreenBrush;
    }

    private void RefreshSystemToggles()
    {
        DisableRecentSwitch.IsChecked = SystemSettingsService.IsRecentDisabled();
        DisablePrefetchSwitch.IsChecked = SystemSettingsService.IsPrefetchDisabled();
    }

    private void RefreshDetectedBrowsers()
    {
        var targets = CleanerService.GetBrowserHistoryTargets(_selectedBrowserTag);
        if (targets.Count == 0)
        {
            DetectedBrowsersText.Text = Loc.T("Файлы History не найдены.", "No History files detected.");
            return;
        }

        var sb = new StringBuilder();
        foreach (var (browser, path, _) in targets)
            sb.AppendLine($"[{browser}] {path}");

        DetectedBrowsersText.Text = sb.ToString().TrimEnd();
    }

    private void RefreshDrives()
    {
        DrivesListControl.ItemsSource = MemoryDriveService.GetDrives();
    }

    private async Task RefreshSteamAccountsAsync()
    {
        _steamAccounts.Clear();
        var list = await Task.Run(SteamService.GetAccounts);

        foreach (var acc in list)
            _steamAccounts.Add(acc);

        SteamEmptyText.Visibility = _steamAccounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var acc in _steamAccounts.Where(a => a.Avatar == null).ToList())
        {
            var remote = await SteamService.FetchRemoteAvatarAsync(acc.SteamId64);
            if (remote != null)
            {
                int idx = _steamAccounts.IndexOf(acc);
                if (idx >= 0)
                {
                    _steamAccounts[idx] = new SteamAccountItem
                    {
                        SteamId64 = acc.SteamId64,
                        AccountName = acc.AccountName,
                        PersonaName = acc.PersonaName,
                        Initials = acc.Initials,
                        Avatar = remote
                    };
                }
            }
        }
    }

    private bool ConfirmCloseBrowsersIfRunning()
    {
        var running = CleanerService.GetRunningTargetBrowsers(_selectedBrowserTag);
        if (running.Count == 0)
            return true;

        string list = string.Join(", ", running);
        string msg = Loc.T(
            $"Обнаружены запущенные браузеры: {list}.\nДля очистки их необходимо закрыть.\n\nПродолжить и закрыть браузеры?",
            $"Running browsers detected: {list}.\nThey must be closed before cleaning.\n\nContinue and close browsers?");

        var answer = MessageBox.Show(msg, "Trace Zero", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK)
        {
            AppendLog(Loc.T("Операция отменена пользователем.", "Operation cancelled by user."));
            return false;
        }

        CleanerService.CloseBrowserProcesses(_selectedBrowserTag, AppendLog);
        return true;
    }

    private void AppendLog(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        if (_appSettings.BetaUnlocked && _appSettings.SaveLogsEnabled)
            AppSettingsService.AppendLogToDisk(line);

        Dispatcher.Invoke(() =>
        {
            CleanupLogBox.AppendText($"{line}{Environment.NewLine}");
            CleanupLogBox.ScrollToEnd();
        });
    }

    private void OnNavigationChanged(object sender, RoutedEventArgs e)
    {
        if (CleanupView == null) return;

        CleanupView.Visibility = NavCleanup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SystemFoldersView.Visibility = NavSystemFolders.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        DisksView.Visibility = NavDisks.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SteamView.Visibility = NavSteam.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TestView.Visibility = NavTest.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        DataUsingView.Visibility = NavDataUsing.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        AboutView.Visibility = NavAbout.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (NavDisks.IsChecked == true)
            RefreshDrives();
        else if (NavSteam.IsChecked == true)
            _ = RefreshSteamAccountsAsync();
        else if (NavDataUsing.IsChecked == true && _allDataUsageApps.Count == 0)
            _ = RefreshDataUsingAsync();
        else if (NavSettings.IsChecked == true)
        {
            RefreshStatusBadges();
            RefreshDetectedBrowsers();
            RefreshAutoClearStatus();
        }
    }

    private async void OnCleanClick(object sender, RoutedEventArgs e)
    {
        var selected = _cleanupOptions.Where(x => x.IsEnabled).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(
                Loc.T("Включите хотя бы один модуль.", "Enable at least one module."),
                "Trace Zero", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (selected.Any(x => x.Category is CleanupCategory.BrowserHistory or CleanupCategory.FullBrowserClear)
            && !ConfirmCloseBrowsersIfRunning())
        {
            return;
        }

        CleanButton.IsEnabled = false;
        CleanupProgress.Visibility = Visibility.Visible;
        CleanupProgress.Value = 0;

        string browserTag = _selectedBrowserTag;
        BrowserHistoryMode mode = _historyMode;
        bool deleteCookies = _appSettings.FullBrowserDeleteCookies;

        AppendLog(Loc.T($"=== Старт очистки ({selected.Count}) ===", $"=== Cleanup started ({selected.Count}) ==="));

        int totalRemoved = 0;
        int totalFailed = 0;

        for (int i = 0; i < selected.Count; i++)
        {
            var option = selected[i];
            option.StatusText = Loc.T("Очистка...", "Cleaning...");

            var result = await Task.Run(() =>
                CleanerService.Execute(option.Category, browserTag, mode, AppendLog, deleteCookies));

            totalRemoved += result.RemovedItems;
            totalFailed += result.FailedItems;
            option.StatusText = result.Summary;
            CleanupProgress.Value = ((i + 1) * 100.0) / selected.Count;
        }

        AppendLog(Loc.T($"=== Готово: удалено {totalRemoved}, ошибок {totalFailed} ===",
                        $"=== Done: removed {totalRemoved}, errors {totalFailed} ==="));

        CleanButton.IsEnabled = true;
        CleanupProgress.Visibility = Visibility.Collapsed;
        RefreshDetectedBrowsers();
    }

    private async void OnCleanSystemFoldersClick(object sender, RoutedEventArgs e)
    {
        var selected = _systemFolders.Where(x => x.IsSelected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(
                Loc.T("Отметьте хотя бы одну папку.", "Select at least one folder."),
                "Trace Zero", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        CleanSystemFoldersButton.IsEnabled = false;
        foreach (var item in selected)
        {
            item.StatusText = Loc.T("Очистка...", "Cleaning...");
            var (_, _, summary) = await Task.Run(() => SystemFoldersService.CleanFolder(item));
            item.StatusText = summary;
            AppendLog($"[SystemFolders] {item.Title}: {summary}");
        }
        CleanSystemFoldersButton.IsEnabled = true;
    }

    private void OnClearClipboardClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.Clear();
            ClipboardStatusText.Text = Loc.T("Буфер обмена очищен.", "Clipboard cleared.");
            AppendLog("[Settings] Clipboard cleared.");
        }
        catch (Exception ex)
        {
            ClipboardStatusText.Text = ex.Message;
        }
    }

    private void OnToggleDriveClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is DriveItem item)
        {
            bool restartExplorer = RestartExplorerCheckBox.IsChecked == true;
            var (ok, msg) = MemoryDriveService.ToggleDriveVisibility(item, restartExplorer);
            DisksStatusText.Text = msg;
            AppendLog($"[Disks] {msg}");
            if (ok) RefreshDrives();
        }
    }

    private void OnRefreshDrivesClick(object sender, RoutedEventArgs e)
    {
        RefreshDrives();
        DisksStatusText.Text = Loc.T("Список обновлён.", "List refreshed.");
    }

    private void OnCleanUsbHistoryClick(object sender, RoutedEventArgs e)
    {
        var (_, msg) = MemoryDriveService.CleanUsbHistory();
        DisksStatusText.Text = msg;
        AppendLog($"[Disks] {msg}");
    }

    private void OnRefreshSteamClick(object sender, RoutedEventArgs e)
    {
        SteamStatusText.Text = "";
        _ = RefreshSteamAccountsAsync();
    }

    private async void OnCleanSteamClick(object sender, RoutedEventArgs e)
    {
        CleanSteamButton.IsEnabled = false;
        SteamStatusText.Text = Loc.T("Очистка Steam...", "Cleaning Steam...");

        var (_, msg) = await SteamService.CleanSteamAsync(AppendLog);
        SteamStatusText.Text = msg;
        await RefreshSteamAccountsAsync();

        CleanSteamButton.IsEnabled = true;
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox cb && cb.SelectedItem is ComboBoxItem item)
        {
            Loc.IsEnglish = item.Tag?.ToString() == "en";
            if (!_isInitializing)
            {
                ApplyLocalization();
                RefreshStatusBadges();
                RefreshDetectedBrowsers();
                RefreshDrives();
            }
        }
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox cb && cb.SelectedItem is ComboBoxItem item)
            ((App)Application.Current).ApplyTheme(item.Tag?.ToString());
    }

    private void OnBrowserChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox cb && cb.SelectedItem is ComboBoxItem item)
        {
            _selectedBrowserTag = item.Tag?.ToString() ?? "All";
            if (!_isInitializing)
                RefreshDetectedBrowsers();
        }
    }

    private void OnHistoryModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox cb && cb.SelectedItem is ComboBoxItem item)
        {
            _historyMode = item.Tag?.ToString() switch
            {
                "HistoryOnly" => BrowserHistoryMode.HistoryOnly,
                "DownloadsOnly" => BrowserHistoryMode.DownloadsOnly,
                _ => BrowserHistoryMode.All
            };
        }
    }

    private void OnDisableRecentClick(object sender, RoutedEventArgs e)
    {
        bool disable = DisableRecentSwitch.IsChecked == true;
        var (ok, msg) = SystemSettingsService.SetRecentDisabled(disable);
        if (!ok) DisableRecentSwitch.IsChecked = !disable;

        SystemToggleStatusText.Text = msg;
        AppendLog(msg);
        RefreshStatusBadges();
    }

    private void OnDisablePrefetchClick(object sender, RoutedEventArgs e)
    {
        bool disable = DisablePrefetchSwitch.IsChecked == true;
        var (ok, msg) = SystemSettingsService.SetPrefetchDisabled(disable);
        if (!ok) DisablePrefetchSwitch.IsChecked = !disable;

        SystemToggleStatusText.Text = msg;
        AppendLog(msg);
        RefreshStatusBadges();
    }

    private void OnRestartAsAdminClick(object sender, RoutedEventArgs e)
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath)) return;

            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            });

            Application.Current.Shutdown();
        }
        catch (Win32Exception)
        {
            AppendLog(Loc.T("Запуск от имени администратора отменён.", "Elevation cancelled."));
        }
    }

    private void OnOpenGitHubClick(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("https://github.com/Rafflynode/Trace-Zero")
        {
            UseShellExecute = true
        });
    }

    private void OnClearLogClick(object sender, RoutedEventArgs e)
        => CleanupLogBox.Clear();

    private void LoadAppSettingsIntoUi()
    {
        _appSettings = AppSettingsService.Load();

        _autoClearFiles.Clear();
        foreach (string f in _appSettings.AutoClearFiles)
            _autoClearFiles.Add(f);

        AutoClearSwitch.IsChecked = _appSettings.AutoClearEnabled;
        SaveLogsSwitch.IsChecked = _appSettings.SaveLogsEnabled;
        FullBrowserCookiesSwitch.IsChecked = _appSettings.FullBrowserDeleteCookies;

        InterfileWindowComboBox.SelectedIndex = _appSettings.InterfileTimeWindow switch
        {
            InterfileWindow.Hour1 => 0,
            InterfileWindow.Hours12 => 1,
            InterfileWindow.Day1 => 2,
            InterfileWindow.Days2 => 3,
            InterfileWindow.Week1 => 4,
            _ => 2
        };

        RefreshAutoClearStatus();
        RefreshBetaUiState();
    }

    private void RefreshBetaUiState()
    {
        if (SaveLogsSwitch == null) return;

        SaveLogsSwitch.IsEnabled = _appSettings.BetaUnlocked;
        if (!_appSettings.BetaUnlocked && SaveLogsSwitch.IsChecked == true)
            SaveLogsSwitch.IsChecked = false;

        if (BetaStatusText != null)
        {
            BetaStatusText.Text = _appSettings.BetaUnlocked
                ? Loc.T("Beta-функции разблокированы.", "Beta features unlocked.")
                : string.Empty;
        }
    }

    private void OnSaveLogsToggleClick(object sender, RoutedEventArgs e)
    {
        if (!_appSettings.BetaUnlocked)
        {
            SaveLogsSwitch.IsChecked = false;
            return;
        }

        _appSettings.SaveLogsEnabled = SaveLogsSwitch.IsChecked == true;
        AppSettingsService.Save(_appSettings);
    }

    private void OnFullBrowserCookiesClick(object sender, RoutedEventArgs e)
    {
        _appSettings.FullBrowserDeleteCookies = FullBrowserCookiesSwitch.IsChecked == true;
        AppSettingsService.Save(_appSettings);
    }

    private void OnActivateBetaClick(object sender, RoutedEventArgs e)
    {
        string code = BetaCodeTextBox.Text.Trim();
        if (string.Equals(code, "222hhh", StringComparison.Ordinal))
        {
            _appSettings.BetaUnlocked = true;
            AppSettingsService.Save(_appSettings);
            RefreshBetaUiState();
            BetaStatusText.Foreground = GreenBrush;
            BetaStatusText.Text = Loc.T("Beta активирована!",
                                        "Beta unlocked! Save logs is now available in Settings.");
        }
        else
        {
            BetaStatusText.Foreground = RedBrush;
            BetaStatusText.Text = Loc.T("Неверный Beta-код.", "Invalid Beta code.");
        }
    }

    private void OnBetaCodeKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
            OnActivateBetaClick(sender, e);
    }

    private void RefreshAutoClearStatus()
    {
        if (AutoClearAgentStatusText == null) return;

        bool active = _appSettings.AutoClearEnabled && AutoClearService.IsAgentRunning();
        if (_appSettings.AutoClearEnabled)
        {
            AutoClearAgentStatusText.Text = active
                ? Loc.T("Фоновый процесс активен (работает даже после закрытия окна).",
                        "Background process is active (keeps running after window closes).")
                : Loc.T("Автоочистка включена, запуск фонового процесса...",
                        "AutoClear enabled, starting background process...");
            AutoClearAgentStatusText.Foreground = GreenBrush;
        }
        else
        {
            AutoClearAgentStatusText.Text = Loc.T("Выключено — файлы при открытии папок не очищаются.",
                                                  "Disabled — files will not be wiped when opening folders.");
            AutoClearAgentStatusText.Foreground = RedBrush;
        }
    }

    private void OnInterfileWindowChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (sender is ComboBox cb && cb.SelectedItem is ComboBoxItem item)
        {
            _appSettings.InterfileTimeWindow = item.Tag?.ToString() switch
            {
                "Hour1" => InterfileWindow.Hour1,
                "Hours12" => InterfileWindow.Hours12,
                "Days2" => InterfileWindow.Days2,
                "Week1" => InterfileWindow.Week1,
                _ => InterfileWindow.Day1
            };
            AppSettingsService.Save(_appSettings);
        }
    }

    private void OnAutoClearToggleClick(object sender, RoutedEventArgs e)
    {
        SetAutoClearEnabled(AutoClearSwitch.IsChecked == true);
    }

    private void SetAutoClearEnabled(bool enabled)
    {
        if (AutoClearSwitch.IsChecked != enabled)
            AutoClearSwitch.IsChecked = enabled;

        _appSettings.AutoClearEnabled = enabled;
        AppSettingsService.Save(_appSettings);

        if (enabled)
            AutoClearService.EnsureAgentRunning();
        else
            AutoClearService.StopAgent();

        _trayService?.UpdateAutoClearState(enabled);
        RefreshAutoClearStatus();
    }

    private void OnAddAutoClearFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = Loc.T("Выберите файлы для AutoClear", "Select files for AutoClear")
        };

        if (dlg.ShowDialog() != true)
            return;

        foreach (string path in dlg.FileNames)
        {
            if (!_appSettings.AutoClearFiles.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                _appSettings.AutoClearFiles.Add(path);
                _autoClearFiles.Add(path);
            }
        }

        AppSettingsService.Save(_appSettings);
    }

    private void OnRemoveAutoClearFileClick(object sender, RoutedEventArgs e)
    {
        if (AutoClearFilesListBox.SelectedItem is not string selected)
            return;

        _appSettings.AutoClearFiles.RemoveAll(x => string.Equals(x, selected, StringComparison.OrdinalIgnoreCase));
        _autoClearFiles.Remove(selected);
        AppSettingsService.Save(_appSettings);
    }

    private void OnLogsTargetCheckChanged(object sender, RoutedEventArgs e)
    {
        if (TestLogsSelectedBadge == null) return;
        UpdateTestLogsLabels();
    }

    private List<LogsTargetLevel> GetSelectedLogsTargets()
    {
        var list = new List<LogsTargetLevel>();
        if (LogsBamCheckBox?.IsChecked == true) list.Add(LogsTargetLevel.BamDam);
        if (LogsUserAssistCheckBox?.IsChecked == true) list.Add(LogsTargetLevel.UserAssist);
        if (LogsShimcacheCheckBox?.IsChecked == true) list.Add(LogsTargetLevel.Shimcache);
        if (LogsAmcacheCheckBox?.IsChecked == true) list.Add(LogsTargetLevel.Amcache);
        return list;
    }

    private void UpdateTestLogsLabels()
    {
        var selected = GetSelectedLogsTargets();
        var names = new List<string>();
        foreach (var t in selected)
        {
            names.Add(t switch
            {
                LogsTargetLevel.BamDam => "BAM / DAM",
                LogsTargetLevel.UserAssist => "UserAssist",
                LogsTargetLevel.Shimcache => "Shimcache",
                LogsTargetLevel.Amcache => "Amcache",
                _ => t.ToString()
            });
        }

        string summary = names.Count switch
        {
            0 => Loc.T("Ничего не выбрано", "None selected"),
            4 => Loc.T("Все (4)", "All (4)"),
            _ => string.Join(", ", names)
        };

        TestLogsSelectedBadge.Text = summary;
        TestLogsTargetDesc.Text = selected.Count == 0
            ? Loc.T("Выберите хотя бы один пункт в выпадающем списке.", "Select at least one target in the dropdown.")
            : Loc.T($"Выбрано для удаления: {summary}", $"Selected for deletion: {summary}");

        LogsDropdownButton.ApplyTemplate();
        if (LogsDropdownButton.Template?.FindName("LogsDropdownSummaryText", LogsDropdownButton) is TextBlock tb)
            tb.Text = summary;
    }

    private async void OnTestLogsDeleteClick(object sender, RoutedEventArgs e)
    {
        var targets = GetSelectedLogsTargets();
        if (targets.Count == 0)
        {
            MessageBox.Show(
                Loc.T("Выберите хотя бы один пункт в списке Logs.", "Select at least one target in Logs."),
                "Trace Zero", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        TestLogsDeleteButton.IsEnabled = false;
        AppendTestLog($"=== Logs ({string.Join(", ", targets)}) ===");

        try
        {
            var (_, _, summary) = await Task.Run(() => TestToolsService.CleanLogsTargets(targets, AppendTestLog));
            AppendTestLog($"[Logs] {summary}");
        }
        catch (Exception ex)
        {
            AppendTestLog($"[Logs] Error: {ex.Message}");
        }
        finally
        {
            TestLogsDeleteButton.IsEnabled = true;
        }
    }

    private async void OnTestEventsCleanClick(object sender, RoutedEventArgs e)
    {
        TestEventsDeleteButton.IsEnabled = false;
        BusyOverlay.Visibility = Visibility.Visible;
        AppendTestLog("=== Events cleaner ===");

        try
        {
            var (_, _, summary) = await Task.Run(() => TestToolsService.CleanEvents(AppendTestLog));
            AppendTestLog($"[Events] {summary}");
        }
        catch (Exception ex)
        {
            AppendTestLog($"[Events] Error: {ex.Message}");
        }
        finally
        {
            BusyOverlay.Visibility = Visibility.Collapsed;
            TestEventsDeleteButton.IsEnabled = true;
        }
    }

    private async void OnTestInterfileClick(object sender, RoutedEventArgs e)
    {
        bool cleanEtw = InterfileEtwCheckBox.IsChecked == true;
        bool cleanSearch = InterfileSearchCheckBox.IsChecked == true;
        InterfileWindow window = _appSettings.InterfileTimeWindow;

        TestInterfileDeleteButton.IsEnabled = false;
        AppendTestLog($"=== Interfile ({window}, ETW={cleanEtw}, Search={cleanSearch}) ===");

        try
        {
            var (_, _, summary) = await Task.Run(() =>
                TestToolsService.RunInterfile(window, cleanEtw, cleanSearch, AppendTestLog));
            AppendTestLog($"[Interfile] {summary}");
        }
        catch (Exception ex)
        {
            AppendTestLog($"[Interfile] Error: {ex.Message}");
        }
        finally
        {
            TestInterfileDeleteButton.IsEnabled = true;
        }
    }

    private async void OnRefreshDataUsingClick(object sender, RoutedEventArgs e)
        => await RefreshDataUsingAsync();

    private async Task RefreshDataUsingAsync()
    {
        RefreshDataUsingButton.IsEnabled = false;
        DataUsingStatusText.Text = Loc.T("Загрузка SRUM (Data Usage)...", "Loading SRUM (Data Usage)...");

        var (items, msg) = await Task.Run(SrumDataUsageService.LoadApps);
        _allDataUsageApps = items;
        ApplyDataUsingFilter();
        DataUsingStatusText.Text = msg;
        RefreshDataUsingButton.IsEnabled = true;
    }

    private void OnDataUsingSearchChanged(object sender, TextChangedEventArgs e)
        => ApplyDataUsingFilter();

    private void ApplyDataUsingFilter()
    {
        string query = DataUsingSearchBox?.Text.Trim() ?? string.Empty;
        _dataUsageApps.Clear();

        foreach (var item in _allDataUsageApps)
        {
            if (string.IsNullOrEmpty(query) ||
                item.AppName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.FullPath.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _dataUsageApps.Add(item);
            }
        }
    }

    private async void OnDeleteDataUsingClick(object sender, RoutedEventArgs e)
    {
        var selectedIds = _allDataUsageApps.Where(x => x.IsSelected).Select(x => x.AppId).ToList();
        if (selectedIds.Count == 0)
        {
            MessageBox.Show(
                Loc.T("Выберите хотя бы одно приложение.", "Select at least one application."),
                "Trace Zero", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DeleteDataUsingButton.IsEnabled = false;
        RefreshDataUsingButton.IsEnabled = false;
        DataUsingStatusText.Text = Loc.T("Удаление выбранных записей...", "Deleting selected entries...");

        var (_, msg) = await Task.Run(() => SrumDataUsageService.DeleteApps(selectedIds));
        DataUsingStatusText.Text = msg;

        await RefreshDataUsingAsync();
        DeleteDataUsingButton.IsEnabled = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            Hide();
            if (!_trayBalloonShown)
            {
                _trayBalloonShown = true;
                _trayService?.ShowMinimizedBalloon();
            }
            return;
        }

        _trayService?.Dispose();
        base.OnClosing(e);
    }

    private void AppendTestLog(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        if (_appSettings.BetaUnlocked && _appSettings.SaveLogsEnabled)
            AppSettingsService.AppendLogToDisk(line);

        Dispatcher.Invoke(() =>
        {
            TestLogBox.AppendText($"{line}{Environment.NewLine}");
            TestLogBox.ScrollToEnd();
        });
    }

    private static SolidColorBrush MakeBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}