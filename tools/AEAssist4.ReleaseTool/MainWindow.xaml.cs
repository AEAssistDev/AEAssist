using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using AEAssist4.ReleaseTool.Core;
using AEAssist4.ReleaseTool.Models;
using AEAssist4.ReleaseTool.Services;
using Microsoft.Win32;

namespace AEAssist4.ReleaseTool;

// 发布主窗口：验证清单 → 对比云端 → 发布；所有网络/哈希工作在后台线程，界面只消费进度快照。
public partial class MainWindow : Window
{
    private readonly ObservableCollection<AcrPackageChoice> _packages = [];
    private readonly ReleaseToolConfig _config;
    private readonly string _configPath;
    private readonly string _versionFilePath;
    private ReleaseSemanticVersion? _version;
    private ReleaseBuildResult? _buildResult;
    private ReleaseManifest? _manifest;
    private ReleasePlan? _plan;
    private CancellationTokenSource? _cancellation;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();

        _config = ToolConfigStore.Load(out _configPath);
        OssDirectoryBox.Text = ResolveInput(_config.Source, ToolPaths.DefaultOssDirectory);
        AcrDirectoryBox.Text = ResolveInput(_config.Acr, ToolPaths.DefaultAcrDirectory);
        BucketBox.Text = _config.Bucket;
        RegionBox.Text = _config.Region;
        PrefixBox.Text = _config.Prefix;
        SecretIdBox.Password = _config.SecretId;
        SecretKeyBox.Password = _config.SecretKey;
        _versionFilePath = ToolPaths.DefaultVersionFile();
        try
        {
            _version = ReleaseVersionFile.ReadVersion(_versionFilePath);
            VersionBox.Text = _version.ToString();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException)
        {
            _version = null;
            VersionBox.Text = "-";
            AppendLog($"版本文件读取失败：{_versionFilePath}：{ex.Message}");
        }

        IncludePdbBox.IsChecked = _config.IncludePdb;
        KeepStaleBox.IsChecked = _config.KeepStale;
        PackageList.ItemsSource = _packages;

        BucketBox.TextChanged += (_, _) => UpdateManifestUrl();
        RegionBox.TextChanged += (_, _) => UpdateManifestUrl();
        PrefixBox.TextChanged += (_, _) => UpdateManifestUrl();

        RefreshPackages();
        UpdateManifestUrl();
        AppendLog("配置文件：" + _configPath);
        AppendLog("版本文件：" + _versionFilePath);
        AppendLog("工具就绪。版本索引：" + ReleaseObjectKeys.IndexUrl(_config.Bucket, _config.Region, _config.Prefix));
    }

    private static string ResolveInput(string value, Func<string> fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback() : ToolPaths.ResolveInputPath(value);

    private void UpdateManifestUrl()
    {
        var bucket = BucketBox.Text.Trim();
        var region = RegionBox.Text.Trim();
        var prefix = ReleaseObjectKeys.NormalizePrefix(PrefixBox.Text);
        ManifestUrlText.Text = string.IsNullOrWhiteSpace(bucket) || string.IsNullOrWhiteSpace(region)
            ? "-"
            : ReleaseObjectKeys.IndexUrl(bucket, region, prefix);
    }

    private void RefreshPackages_Click(object sender, RoutedEventArgs e) => RefreshPackages();

    private void RefreshPackages()
    {
        var previous = _packages.Where(package => package.IsSelected)
            .Select(package => package.FolderName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var configured = _config.Packages.ToHashSet(StringComparer.OrdinalIgnoreCase);

        _packages.Clear();
        var acrDirectory = AcrDirectoryBox.Text.Trim();
        if (!Directory.Exists(acrDirectory))
        {
            AppendLog($"ACR 目录不存在：{acrDirectory}");
            return;
        }

        foreach (var directory in Directory.GetDirectories(acrDirectory).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(directory);
            if (!File.Exists(Path.Combine(directory, name + ".dll")))
                continue;
            if (File.Exists(Path.Combine(directory, ".acr-source.json")))
            {
                AppendLog($"跳过外部仓库管理的 ACR：{name}");
                continue;
            }

            var selected = previous.Count == 0
                ? configured.Count == 0 || configured.Contains(name)
                : previous.Contains(name);
            _packages.Add(new AcrPackageChoice(name, selected));
        }

        AppendLog($"发现 {_packages.Count} 个可发布 ACR 包。");
    }

    private void BrowseOss_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder("选择 OssRelease 目录", OssDirectoryBox.Text) is { } directory)
            OssDirectoryBox.Text = directory;
    }

    private void BrowseAcr_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder("选择 ACR 目录", AcrDirectoryBox.Text) is { } directory)
        {
            AcrDirectoryBox.Text = directory;
            RefreshPackages();
        }
    }

    private static string? PickFolder(string title, string current)
    {
        var dialog = new OpenFolderDialog { Title = title };
        if (Directory.Exists(current))
            dialog.InitialDirectory = current;
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    private void SelectAllPackages_Click(object sender, RoutedEventArgs e)
    {
        foreach (var package in _packages)
            package.IsSelected = true;
    }

    private void SelectNoPackages_Click(object sender, RoutedEventArgs e)
    {
        foreach (var package in _packages)
            package.IsSelected = false;
    }

    private async void Validate_Click(object sender, RoutedEventArgs e) => await ValidateAsync();

    private async Task ValidateAsync()
    {
        if (_busy)
            return;

        SetBusy(true);
        _cancellation = new CancellationTokenSource();
        try
        {
            await RunValidateCoreAsync(_cancellation.Token);
        }
        finally
        {
            _cancellation?.Dispose();
            _cancellation = null;
            SetBusy(false);
        }
    }

    private async Task<bool> RunValidateCoreAsync(CancellationToken cancellationToken)
    {
        var options = BuildOptions();
        if (options is null)
            return false;

        try
        {
            _manifest = null;
            _plan = null;
            var progress = new Progress<ReleaseBuildProgress>(value =>
            {
                StatusText.Text = $"校验 {value.Completed}/{value.Total}";
                ProgressBar.Value = value.Total > 0 ? (double)value.Completed / value.Total * 100 : 0;
            });

            _buildResult = await Task.Run(
                () => ReleaseManifestBuilder.Build(options, progress, cancellationToken),
                cancellationToken);
            _manifest = _buildResult.Manifest;

            var manifestPath = LocalManifestPath(options.OssDirectory);
            ReleaseManifestJson.Write(manifestPath, _manifest);
            SaveSettings();

            AppendLog($"清单已生成：{manifestPath}");
            AppendLog($"文件 {_manifest.Files.Count} 个，ACR {_buildResult.AcrPackages.Count} 个包，releaseId={_manifest.ReleaseId}");
            foreach (var warning in _buildResult.Warnings)
                AppendLog("警告：" + warning);
            StatusText.Text = "清单校验通过";
            ProgressBar.Value = 100;
            return true;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消";
            AppendLog("校验已取消。");
            return false;
        }
        catch (Exception ex)
        {
            StatusText.Text = "校验失败";
            AppendLog("校验失败：" + ex.Message);
            MessageBox.Show(this, ex.Message, "校验失败", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private ReleaseBuildOptions? BuildOptions()
    {
        var oss = OssDirectoryBox.Text.Trim();
        var acr = AcrDirectoryBox.Text.Trim();

        if (!Directory.Exists(oss))
        {
            MessageBox.Show(this, "OssRelease 目录不存在。请先运行 build-release.bat。", "目录无效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        if (!Directory.Exists(acr))
        {
            MessageBox.Show(this, "ACR 目录不存在。请先运行 build-release.bat。", "目录无效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        if (_version is not { } version)
        {
            MessageBox.Show(this, $"版本文件无效：{_versionFilePath}", "版本无效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        var selected = SelectedPackageNames();
        var all = _packages.Count;
        if (all == 0)
        {
            MessageBox.Show(this, "没有可发布的 ACR 包。", "ACR 为空", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        return new ReleaseBuildOptions
        {
            OssDirectory = Path.GetFullPath(oss),
            AcrDirectory = Path.GetFullPath(acr),
            SelectedAcrPackages = selected.Count == all ? null : selected,
            IncludePdb = IncludePdbBox.IsChecked == true,
            ReleaseVersion = version.ToString(),
            VerifyOssHashes = true,
        };
    }

    private List<string> SelectedPackageNames()
        => _packages.Where(package => package.IsSelected).Select(package => package.FolderName).ToList();

    private static string LocalManifestPath(string ossDirectory)
    {
        var normalized = Path.GetFullPath(ossDirectory).TrimEnd(Path.DirectorySeparatorChar);
        var parent = Path.GetDirectoryName(normalized) ?? normalized;
        return Path.Combine(parent, "ReleaseManifest.json");
    }

    private async void Diff_Click(object sender, RoutedEventArgs e) => await DiffAsync();

    private async Task DiffAsync()
    {
        if (_busy)
            return;

        SetBusy(true);
        _cancellation = new CancellationTokenSource();
        try
        {
            if (_manifest is null && !await RunValidateCoreAsync(_cancellation.Token))
                return;

            if (_manifest is null)
                return;

            if (_version is not { } version)
            {
                MessageBox.Show(this, $"版本文件无效：{_versionFilePath}", "版本无效", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var publisher = CreatePublisher();
            if (publisher is null)
                return;
            StatusText.Text = "读取云端清单...";
            string? error = null;
            var remote = await Task.Run(() => publisher.TryGetRemoteManifest(version.ToString(), out error), _cancellation.Token);
            if (error is not null)
                throw new InvalidOperationException(error);

            _plan = ReleaseDiff.Compute(
                _manifest,
                remote,
                new ReleaseDiffOptions
                {
                    KeepStale = KeepStaleBox.IsChecked == true,
                    SelectedAcrPackages = SelectedPackageNames(),
                });

            AppendLog(_plan.FirstPublish
                ? "云端尚无清单：首次发布。"
                : $"云端清单：{remote?.Files.Count ?? 0} 个文件。");
            AppendLog($"上传 {_plan.Upload.Count} 个（{_plan.UploadBytes / 1024.0 / 1024.0:F2} MB），" +
                      $"删除 {_plan.Delete.Count} 个，跳过 {_plan.Unchanged.Count} 个。");
            StatusText.Text = "对比完成";
            ProgressBar.Value = 100;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消";
        }
        catch (Exception ex)
        {
            StatusText.Text = "对比失败";
            AppendLog("对比失败：" + ex.Message);
            MessageBox.Show(this, ex.Message, "对比失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _cancellation?.Dispose();
            _cancellation = null;
            SetBusy(false);
        }
    }

    private async void Publish_Click(object sender, RoutedEventArgs e) => await PublishAsync();

    private async Task PublishAsync()
    {
        if (_busy)
            return;

        SetBusy(true);
        _cancellation = new CancellationTokenSource();
        try
        {
            if (_manifest is null && !await RunValidateCoreAsync(_cancellation.Token))
                return;

            if (_manifest is null)
                return;

            if (_version is not { } version)
            {
                MessageBox.Show(this, $"版本文件无效：{_versionFilePath}", "版本无效", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var publisher = CreatePublisher();
            if (publisher is null)
                return;

            string? error = null;
            StatusText.Text = "读取版本索引...";
            var index = await Task.Run(() => publisher.TryGetIndex(out error), _cancellation.Token);
            if (index is null)
            {
                MessageBox.Show(this, error ?? "读取 versions.json 失败。", "读取版本索引失败", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var remote = await Task.Run(() => publisher.TryGetRemoteManifest(version.ToString(), out error), _cancellation.Token);
            if (error is not null)
            {
                MessageBox.Show(this, error, "读取云端清单失败", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _plan = ReleaseDiff.Compute(
                _manifest,
                remote,
                new ReleaseDiffOptions
                {
                    KeepStale = KeepStaleBox.IsChecked == true,
                    SelectedAcrPackages = SelectedPackageNames(),
                });
            var entry = new ReleaseVersionEntry
            {
                Version = version.ToString(),
                ReleaseId = _manifest.ReleaseId ?? string.Empty,
                PublishedAtUtc = DateTimeOffset.UtcNow,
                FileCount = _manifest.Files.Count,
                TotalBytes = _manifest.Files.Sum(file => file.Size),
            };
            index.Upsert(entry);
            var expired = index.Trim(3);
            var expiredText = expired.Count == 0 ? "无" : string.Join(", ", expired.Select(item => item.Version));

            var confirm = MessageBox.Show(
                this,
                $"发布 {version} 到\n{publisher.IndexUrl}\n\n" +
                $"上传 {_plan.Upload.Count} 个文件（{_plan.UploadBytes / 1024.0 / 1024.0:F2} MB），删除 {_plan.Delete.Count} 个旧文件。\n" +
                $"保留最近 3 个版本，本次删除过期版本：{expiredText}\n继续？",
                "确认发布",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.OK)
                return;

            var oss = Path.GetFullPath(OssDirectoryBox.Text.Trim());
            var acr = Path.GetFullPath(AcrDirectoryBox.Text.Trim());
            var manifestPath = LocalManifestPath(oss);
            var progress = new Progress<ReleaseProgress>(value =>
            {
                StatusText.Text = value.Message;
                ProgressBar.IsIndeterminate = value.Fraction < 0;
                if (value.Fraction >= 0)
                    ProgressBar.Value = value.Fraction * 100;
            });

            await publisher.PublishAsync(
                _manifest,
                manifestPath,
                _plan.Upload,
                _plan.Delete,
                path => path.StartsWith("ACR/", StringComparison.Ordinal)
                    ? Path.Combine(acr, path[4..].Replace('/', Path.DirectorySeparatorChar))
                    : Path.Combine(oss, path.Replace('/', Path.DirectorySeparatorChar)),
                entry,
                index,
                expired,
                KeepStaleBox.IsChecked == true,
                progress,
                _cancellation.Token);

            var nextVersion = version.NextPatch();
            ReleaseVersionFile.WriteVersion(_versionFilePath, nextVersion);
            _version = nextVersion;
            VersionBox.Text = nextVersion.ToString();

            SaveSettings();
            AppendLog($"发布成功：{publisher.IndexUrl}（{version}）；version.json -> {nextVersion}");
            StatusText.Text = "发布成功";
            ProgressBar.IsIndeterminate = false;
            ProgressBar.Value = 100;
            try
            {
                Clipboard.SetText(publisher.IndexUrl);
            }
            catch
            {
                // 剪贴板被占用时忽略，URL 已写入日志。
            }

            MessageBox.Show(
                this,
                $"发布成功，版本索引 URL 已复制到剪贴板：\n{publisher.IndexUrl}\n\n" +
                $"version.json 已自增到 {nextVersion}，记得提交并推送。",
                "发布成功",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消";
            AppendLog("发布已取消；manifest.json 未更新。");
        }
        catch (Exception ex)
        {
            StatusText.Text = "发布失败";
            AppendLog("发布失败：" + ex.Message);
            MessageBox.Show(this, ex.Message, "发布失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _cancellation?.Dispose();
            _cancellation = null;
            ProgressBar.IsIndeterminate = false;
            SetBusy(false);
        }
    }

    private CosReleasePublisher? CreatePublisher()
    {
        var bucket = BucketBox.Text.Trim();
        var region = RegionBox.Text.Trim();
        var prefix = PrefixBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(bucket) || string.IsNullOrWhiteSpace(region))
        {
            MessageBox.Show(this, "Bucket 与 Region 不能为空。", "COS 配置无效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        var secretId = SecretIdBox.Password;
        var secretKey = SecretKeyBox.Password;
        if (string.IsNullOrWhiteSpace(secretId))
            secretId = Environment.GetEnvironmentVariable("TENCENTCLOUD_SECRET_ID") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(secretKey))
            secretKey = Environment.GetEnvironmentVariable("TENCENTCLOUD_SECRET_KEY") ?? string.Empty;

        if (string.IsNullOrWhiteSpace(secretId) || string.IsNullOrWhiteSpace(secretKey))
        {
            MessageBox.Show(
                this,
                "缺少 COS 凭据。请填写 SecretId/SecretKey，或设置环境变量 TENCENTCLOUD_SECRET_ID / TENCENTCLOUD_SECRET_KEY。",
                "缺少凭据",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return null;
        }

        return new CosReleasePublisher(bucket, region, prefix, secretId, secretKey);
    }

    private void SaveSettings()
    {
        _config.Source = OssDirectoryBox.Text.Trim();
        _config.Acr = AcrDirectoryBox.Text.Trim();
        _config.Bucket = BucketBox.Text.Trim();
        _config.Region = RegionBox.Text.Trim();
        _config.Prefix = PrefixBox.Text.Trim();
        _config.Packages = _packages.Where(package => package.IsSelected).Select(package => package.FolderName).ToList();
        _config.IncludePdb = IncludePdbBox.IsChecked == true;
        _config.KeepStale = KeepStaleBox.IsChecked == true;
        _config.SecretId = SecretIdBox.Password;
        _config.SecretKey = SecretKeyBox.Password;
        ToolConfigStore.Save(_config, _configPath);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        OssDirectoryBox.IsEnabled = !busy;
        AcrDirectoryBox.IsEnabled = !busy;
        VersionBox.IsEnabled = !busy;
        PackageList.IsEnabled = !busy;
        BucketBox.IsEnabled = !busy;
        RegionBox.IsEnabled = !busy;
        PrefixBox.IsEnabled = !busy;
        SecretIdBox.IsEnabled = !busy;
        SecretKeyBox.IsEnabled = !busy;
        IncludePdbBox.IsEnabled = !busy;
        KeepStaleBox.IsEnabled = !busy;
        ValidateButton.IsEnabled = !busy;
        DiffButton.IsEnabled = !busy;
        PublishButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        if (!busy)
            ProgressBar.IsIndeterminate = false;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _cancellation?.Cancel();
        StatusText.Text = "正在取消...";
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(FileLog.LogPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "无法打开日志", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AppendLog(string message)
    {
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogBox.ScrollToEnd();
        FileLog.Write(message);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _cancellation?.Cancel();
        base.OnClosing(e);
    }
}
