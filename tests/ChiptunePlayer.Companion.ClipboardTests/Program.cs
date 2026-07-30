using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using ChiptunePlayer.Companion;

static class NativeMethods
{
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool OpenClipboard(nint newOwner);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseClipboard();
}

static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--hold"))
            return HoldClipboard();

        try
        {
            TestLanguageToggle();
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(
                "FAIL: " + (exception.InnerException ?? exception));
            return 1;
        }

        ProcessStartInfo startInfo = new()
        {
            FileName = Environment.ProcessPath
                ?? throw new InvalidOperationException("Test executable path is unavailable."),
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--hold");
        using Process locker = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Clipboard locker did not start.");

        try
        {
            string? status = locker.StandardOutput.ReadLine();
            if (status is null || !status.StartsWith("READY "))
                throw new InvalidOperationException(
                    "Clipboard locker failed to acquire the clipboard: " + status);
            if (locker.HasExited)
                throw new InvalidOperationException(
                    "Clipboard locker exited before the contention test.");

            Type nativeClipboard = typeof(MainWindow).Assembly.GetType(
                "ChiptunePlayer.Companion.NativeClipboard",
                throwOnError: true)!;
            MethodInfo trySetText = nativeClipboard.GetMethod(
                "TrySetText",
                BindingFlags.Public | BindingFlags.Static)!;

            Stopwatch timer = Stopwatch.StartNew();
            bool copied = (bool)trySetText.Invoke(
                null,
                new object[] { nint.Zero, "http://127.0.0.1:8000/game.nes" })!;
            timer.Stop();

            if (copied)
                throw new InvalidOperationException(
                    "Clipboard copy succeeded while another process owned it.");
            if (timer.ElapsedMilliseconds >= 250)
                throw new InvalidOperationException(
                    $"Clipboard contention blocked for {timer.ElapsedMilliseconds} ms.");

            Console.WriteLine(
                "OK: cross-process clipboard contention returned without blocking"
                + $" ({timer.ElapsedMilliseconds} ms)");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(
                "FAIL: " + (exception.InnerException ?? exception));
            return 1;
        }
        finally
        {
            locker.StandardInput.WriteLine();
            if (!locker.WaitForExit(1_000))
                locker.Kill();
        }
    }

    private static void TestLanguageToggle()
    {
        App app = new();
        app.InitializeComponent();
        MainWindow window = new();
        Button languageButton = GetControl<Button>(window, "LanguageButton");
        Button copyUrlButton = GetControl<Button>(window, "CopyUrlButton");
        TextBlock prerequisite =
            GetControl<TextBlock>(window, "PrerequisiteText");
        TextBlock step1 = GetControl<TextBlock>(window, "Step1Text");
        TextBlock step2 = GetControl<TextBlock>(window, "Step2Text");
        TextBlock step4 = GetControl<TextBlock>(window, "Step4Text");
        TextBlock step5 = GetControl<TextBlock>(window, "Step5Text");
        MethodInfo toggle = typeof(MainWindow).GetMethod(
            "Language_Click",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException(
                "Language toggle handler was not found.");

        bool startedInJapanese = step4.Text.Contains("貼り付け");
        AssertExactLabels(
            startedInJapanese, prerequisite.Text, step1.Text, step2.Text);
        string firstStep4 = step4.Text;
        toggle.Invoke(
            window,
            new object[] { languageButton, new RoutedEventArgs() });

        if (step4.Text == firstStep4)
            throw new InvalidOperationException(
                "Language toggle did not change tutorial step 4.");
        AssertExactLabels(
            !startedInJapanese, prerequisite.Text, step1.Text, step2.Text);
        if (startedInJapanese)
        {
            if (copyUrlButton.Content?.ToString() != "Copy URL"
                || !step5.Text.Contains("close this app"))
                throw new InvalidOperationException(
                    "Language toggle did not render the English UI.");
        }
        else if (copyUrlButton.Content?.ToString() != "URLをコピー"
            || !step5.Text.Contains("このアプリ"))
        {
            throw new InvalidOperationException(
                "Language toggle did not render the Japanese UI.");
        }

        toggle.Invoke(
            window,
            new object[] { languageButton, new RoutedEventArgs() });
        if (step4.Text != firstStep4)
            throw new InvalidOperationException(
                "Second language toggle did not restore the initial UI.");

        Console.WriteLine(
            "OK: English/Japanese tutorial toggle rendered both languages");
    }

    private static void AssertExactLabels(
        bool japanese,
        string prerequisite,
        string step1,
        string step2)
    {
        string expectedPrerequisite = japanese
            ? "VRChatで「信頼されていないURLを許可」を有効にします。無効の場合、localhostから読み込めません。"
            : "Enable “Allow Untrusted URLs” in VRChat. Localhost downloads are blocked without it.";
        string expectedStep1 = japanese
            ? ".nesファイルを選択またはドロップします。「互換性あり・配信準備完了」と表示されるまで待ちます。"
            : "Select or drop a .nes file. Wait until “Compatible and ready to serve” appears.";
        string expectedStep2 = japanese
            ? "「Blank Cartridge」を「Just Famicom」のゲーム機に挿入します。「BLANK CARTRIDGE CONFIG」パネルが表示されます。"
            : "Insert “Blank Cartridge” into the console for “Just Famicom”. The “BLANK CARTRIDGE CONFIG” panel will appear.";
        if (prerequisite != expectedPrerequisite
            || step1 != expectedStep1
            || step2 != expectedStep2)
            throw new InvalidOperationException(
                "Localized labels do not match their authoritative UI text.");
    }

    private static T GetControl<T>(MainWindow window, string fieldName)
        where T : class
    {
        FieldInfo field = typeof(MainWindow).GetField(
            fieldName,
            BindingFlags.Instance | BindingFlags.Public
                | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException(
                "UI field was not found: " + fieldName);
        return field.GetValue(window) as T
            ?? throw new InvalidOperationException(
                "UI field has an unexpected type: " + fieldName);
    }

    private static int HoldClipboard()
    {
        Window owner = new()
        {
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Width = 1,
            Height = 1,
            Left = -10_000,
            Top = -10_000
        };
        nint ownerHandle = new WindowInteropHelper(owner).EnsureHandle();
        for (int attempt = 0; attempt < 40; attempt++)
        {
            if (NativeMethods.OpenClipboard(ownerHandle))
            {
                Console.WriteLine("READY " + Environment.ProcessId);
                Console.Out.Flush();
                Console.ReadLine();
                NativeMethods.CloseClipboard();
                owner.Close();
                return 0;
            }
            Thread.Sleep(25);
        }

        Console.WriteLine("FAILED");
        Console.Out.Flush();
        owner.Close();
        return 1;
    }
}
