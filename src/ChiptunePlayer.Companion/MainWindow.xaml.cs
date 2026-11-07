using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ChiptunePlayer.Companion.Core;
using Microsoft.Win32;

namespace ChiptunePlayer.Companion;

public partial class MainWindow : Window
{
    private enum ServerUiState
    {
        Starting,
        Running,
        Error,
        Stopping
    }

    private enum RomUiState
    {
        None,
        Inspecting,
        Compatible,
        Incompatible,
        ReadError
    }

    private enum ActivityUiState
    {
        None,
        Copied,
        ClipboardError,
        Served
    }

    private static readonly Brush RunningBrush =
        new SolidColorBrush(Color.FromRgb(101, 214, 165));
    private static readonly Brush WarningBrush =
        new SolidColorBrush(Color.FromRgb(231, 182, 90));
    private static readonly Brush ErrorBrush =
        new SolidColorBrush(Color.FromRgb(241, 108, 103));

    private readonly RomSnapshotStore _store = new();
    private readonly LoopbackRomServer _server;
    private bool _isJapanese;
    private bool _closing;
    private ServerUiState _serverState = ServerUiState.Starting;
    private RomUiState _romState = RomUiState.None;
    private ActivityUiState _activityState = ActivityUiState.None;
    private string _serverError = "";
    private string _selectedRomName = "";
    private string _romReadError = "";
    private RomInspectionResult? _inspection;
    private int _servedByteLength;
    private DateTimeOffset _servedAt;

    public MainWindow()
    {
        InitializeComponent();
        _isJapanese =
            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja";
        _server = new LoopbackRomServer(_store);
        ServerUrlText.Text = _server.RomUrl;
        _server.RomServed += Server_RomServed;
        Loaded += MainWindow_Loaded;
        ApplyLanguage();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _server.StartAsync();
            ServerIndicator.Fill = RunningBrush;
            _serverState = ServerUiState.Running;
            RenderServerStatus();
        }
        catch (Exception exception)
        {
            ServerIndicator.Fill = ErrorBrush;
            _serverState = ServerUiState.Error;
            _serverError = exception.GetBaseException().Message;
            RenderServerStatus();
        }
    }

    private void Language_Click(object sender, RoutedEventArgs e)
    {
        _isJapanese = !_isJapanese;
        ApplyLanguage();
    }

    private async void SelectRom_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = _isJapanese ? "NES ROMを選択" : "Select an NES ROM",
            Filter = _isJapanese
                ? "NES ROM (*.nes)|*.nes|すべてのファイル (*.*)|*.*"
                : "NES ROM (*.nes)|*.nes|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true)
            await SelectRomAsync(dialog.FileName);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = TryGetSingleFile(e.Data, out _)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (TryGetSingleFile(e.Data, out string? path) && path is not null)
            await SelectRomAsync(path);
    }

    private static bool TryGetSingleFile(IDataObject data, out string? path)
    {
        path = null;
        if (!data.GetDataPresent(DataFormats.FileDrop))
            return false;
        if (data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files)
            return false;
        path = files[0];
        return true;
    }

    private async Task SelectRomAsync(string path)
    {
        _selectedRomName = System.IO.Path.GetFileName(path);
        _inspection = null;
        _romState = RomUiState.Inspecting;
        CompatibilityText.Foreground = WarningBrush;
        RenderRomStatus();
        _store.Clear();

        try
        {
            (RomInspectionResult inspection, byte[]? bytes) =
                await RomInspector.ReadAndInspectAsync(path);
            if (!inspection.IsCompatible || bytes is null)
            {
                CompatibilityText.Foreground = ErrorBrush;
                _inspection = inspection;
                _romState = RomUiState.Incompatible;
                RenderRomStatus();
                return;
            }

            _store.Publish(inspection, bytes);
            CompatibilityText.Foreground = RunningBrush;
            _inspection = inspection;
            _romState = RomUiState.Compatible;
            RenderRomStatus();
        }
        catch (Exception exception)
        {
            _store.Clear();
            CompatibilityText.Foreground = ErrorBrush;
            _romReadError = exception.GetBaseException().Message;
            _romState = RomUiState.ReadError;
            RenderRomStatus();
        }
    }

    private async void CopyUrl_Click(object sender, RoutedEventArgs e)
    {
        CopyUrlButton.IsEnabled = false;
        try
        {
            const int Attempts = 5;
            for (int attempt = 1; attempt <= Attempts; attempt++)
            {
                nint owner = new WindowInteropHelper(this).Handle;
                if (NativeClipboard.TrySetText(owner, _server.RomUrl))
                {
                    LastRequestText.Foreground = RunningBrush;
                    _activityState = ActivityUiState.Copied;
                    RenderActivity();
                    return;
                }

                if (attempt < Attempts)
                    await Task.Delay(50);
            }

            LastRequestText.Foreground = ErrorBrush;
            _activityState = ActivityUiState.ClipboardError;
            RenderActivity();
        }
        catch (Exception)
        {
            // Clipboard failures must never terminate the companion app.
            LastRequestText.Foreground = ErrorBrush;
            _activityState = ActivityUiState.ClipboardError;
            RenderActivity();
        }
        finally
        {
            CopyUrlButton.IsEnabled = true;
        }
    }

    private void Server_RomServed(object? sender, RomServedEventArgs e)
    {
        if (_closing)
            return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_closing)
                return;
            _servedByteLength = e.ByteLength;
            _servedAt = e.ServedAt;
            _activityState = ActivityUiState.Served;
            RenderActivity();
            LastRequestText.Foreground =
                (Brush)FindResource("SecondaryText");
        });
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_closing)
        {
            base.OnClosing(e);
            return;
        }

        // Cancel the first close request while Kestrel stops asynchronously.
        // Blocking the dispatcher here would prevent WPF from completing the
        // window close if a server request were finishing at the same time.
        e.Cancel = true;
        _closing = true;
        CopyUrlButton.IsEnabled = false;
        ServerIndicator.Fill = WarningBrush;
        _serverState = ServerUiState.Stopping;
        RenderServerStatus();
        _server.RomServed -= Server_RomServed;
        base.OnClosing(e);

        try
        {
            await _server.DisposeAsync();
        }
        catch
        {
            // Process termination is still safe: Kestrel uses background
            // threads, and this app owns no persistent ROM state.
        }

        _ = Dispatcher.BeginInvoke(Close);
    }

    private void ApplyLanguage()
    {
        LanguageButton.Content = _isJapanese ? "English" : "日本語";
        CopyUrlButton.Content = _isJapanese ? "URLをコピー" : "Copy URL";
        DropRomText.Text = _isJapanese
            ? ".nesファイルをここへドロップ"
            : "Drop a .nes file here";
        OrText.Text = _isJapanese ? "または" : "or";
        SelectRomButton.Content = _isJapanese ? "ROMを選択" : "Select ROM";
        TutorialTitleText.Text =
            _isJapanese ? "ローカルROMを読み込む" : "LOAD A LOCAL ROM";
        TutorialSubtitleText.Text = _isJapanese
            ? "以下の手順を順番に行ってください。"
            : "Follow these steps in order.";
        PrerequisiteLabelText.Text =
            _isJapanese ? "事前準備" : "PREREQUISITE";
        PrerequisiteText.Text = _isJapanese
            ? "VRChatで「信頼されていないURLを許可」を有効にします。無効の場合、localhostから読み込めません。"
            : "Enable “Allow Untrusted URLs” in VRChat. Localhost downloads are blocked without it.";

        string companion = _isJapanese ? "コンパニオン" : "COMPANION";
        string world = _isJapanese ? "ワールド" : "WORLD";
        Step1LabelText.Text = companion;
        Step2LabelText.Text = world;
        Step3LabelText.Text = companion;
        Step4LabelText.Text = world;
        Step5LabelText.Text = companion;
        Step1Text.Text = _isJapanese
            ? ".nesファイルを選択またはドロップします。「互換性あり・配信準備完了」と表示されるまで待ちます。"
            : "Select or drop a .nes file. Wait until “Compatible and ready to serve” appears.";
        Step2Text.Text = _isJapanese
            ? "「Blank Cartridge」を「Just Famicom」のゲーム機に挿入します。「BLANK CARTRIDGE CONFIG」パネルが表示されます。"
            : "Insert “Blank Cartridge” into the console for “Just Famicom”. The “BLANK CARTRIDGE CONFIG” panel will appear.";
        Step3Text.Text =
            _isJapanese ? "「URLをコピー」を押します。" : "Click Copy URL.";
        Step4Text.Text = _isJapanese
            ? "URLを貼り付け、ゲーム機にインタラクトしてゲームを起動します。"
            : "Paste the URL, then interact with the console to start the game.";
        Step5Text.Text = _isJapanese
            ? "ゲームが起動したら、このアプリは閉じてかまいません。"
            : "Once the game starts, you can close this app.";

        RenderServerStatus();
        RenderRomStatus();
        RenderActivity();
    }

    private void RenderServerStatus()
    {
        ServerStatusText.Text = _serverState switch
        {
            ServerUiState.Running => _isJapanese
                ? "このPC内でのみサーバーを実行中"
                : "Server running on this PC only",
            ServerUiState.Error => (_isJapanese
                ? "ポート8000を開始できませんでした: "
                : "Could not start port 8000: ") + _serverError,
            ServerUiState.Stopping => _isJapanese
                ? "ローカルサーバーを停止中..."
                : "Stopping local server...",
            _ => _isJapanese
                ? "ローカルサーバーを起動中..."
                : "Starting local server..."
        };
    }

    private void RenderRomStatus()
    {
        RomNameText.Text = _romState == RomUiState.None
            ? (_isJapanese ? "ROM未選択" : "No ROM selected")
            : _selectedRomName;
        HashText.Text = "";
        RomDetailsText.Text = "";

        switch (_romState)
        {
            case RomUiState.Inspecting:
                CompatibilityText.Text =
                    _isJapanese ? "ROMを確認中..." : "Inspecting ROM...";
                break;
            case RomUiState.Compatible:
                CompatibilityText.Text = _isJapanese
                    ? "互換性あり・配信準備完了"
                    : "Compatible and ready to serve";
                if (_inspection is not null)
                {
                    RomDetailsText.Text =
                        $"Mapper {_inspection.Mapper}  ·  "
                        + $"PRG {_inspection.PrgKiB:N0} KiB  ·  "
                        + $"CHR {_inspection.ChrKiB:N0} KiB  ·  "
                        + $"{_inspection.ByteLength:N0} bytes";
                    HashText.Text = "SHA-256  " + _inspection.Sha256;
                }
                break;
            case RomUiState.Incompatible:
                if (_inspection is not null)
                {
                    CompatibilityText.Text =
                        LocalizeInspectionError(_inspection);
                    if (_inspection.ByteLength > 0)
                        RomDetailsText.Text =
                            $"{_inspection.ByteLength:N0} bytes";
                }
                break;
            case RomUiState.ReadError:
                CompatibilityText.Text = (_isJapanese
                    ? "ROMを読み込めませんでした: "
                    : "Could not read ROM: ") + _romReadError;
                break;
            default:
                CompatibilityText.Text = _isJapanese
                    ? "ローカルiNES ROMを選択してください。"
                    : "Select a local iNES ROM to make it available to VRChat.";
                break;
        }
    }

    private string LocalizeInspectionError(RomInspectionResult inspection)
    {
        if (!_isJapanese)
            return inspection.Error;
        return inspection.Error switch
        {
            "The selected file no longer exists." =>
                "選択したファイルは存在しません。",
            "ROM is larger than 2 MiB." =>
                "ROMが2 MiBを超えています。",
            "Invalid iNES header." =>
                "iNESヘッダーが無効です。",
            "Unsupported NES 2.0 header." =>
                "このNES 2.0ヘッダーには対応していません。",
            "MMC6 is not supported." =>
                "MMC6には対応していません。",
            "PRG/CHR size is not supported." =>
                "このPRG/CHRサイズには対応していません。",
            "ROM data is shorter than its iNES header declares." =>
                "ROMデータがiNESヘッダーで宣言されたサイズより短いです。",
            _ when inspection.Error.StartsWith("Mapper ") =>
                $"Mapper {inspection.Mapper}には対応していません。",
            _ => inspection.Error
        };
    }

    private void RenderActivity()
    {
        LastRequestText.Text = _activityState switch
        {
            ActivityUiState.Copied => _isJapanese
                ? "URLをクリップボードへコピーしました。"
                : "URL copied to clipboard.",
            ActivityUiState.ClipboardError => _isJapanese
                ? "クリップボードを使用できません。URLを選択してCtrl+Cを押してください。"
                : "Could not access the clipboard. Select the URL and press Ctrl+C.",
            ActivityUiState.Served => _isJapanese
                ? $"最終リクエスト: {_servedByteLength:N0} bytesを"
                    + $"{_servedAt.ToLocalTime():HH:mm:ss}に配信"
                : $"Last request: served {_servedByteLength:N0} bytes at "
                    + _servedAt.ToLocalTime().ToString("HH:mm:ss"),
            _ => _isJapanese ? "最終リクエスト: なし" : "Last request: none"
        };
    }
}
