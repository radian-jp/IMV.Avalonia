using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using RadianTools.UI.Controls;
using RadianTools.UI.Imaging;

namespace IMV.Views;

/// <summary>
/// アプリの終了時に、サムネイルの登録が終わるのを待つダイアログ
/// </summary>
public partial class ThumbnailCacheProgressWindow : Window
{
    private readonly ThumbnailFactory? _factory;
    private readonly int _total;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    /// <summary>登録が終わったか、破棄することが決まったかどうか</summary>
    private bool _finished;
    private bool _confirming;

    /// <summary>
    /// デザイン画面・Runtime Loader用
    /// </summary>
    public ThumbnailCacheProgressWindow() => InitializeComponent();

    private ThumbnailCacheProgressWindow(ThumbnailFactory factory) : this()
    {
        _factory = factory;
        _total = Math.Max(1, factory.PendingCount);
        progressBar.Maximum = _total;
        _timer.Tick += (_, _) => UpdateProgress();
        UpdateProgress();
    }

    /// <summary>
    /// 登録が終わるか、残りを破棄するまでダイアログを表示する。
    /// </summary>
    public static async Task ShowAsync(Window owner, ThumbnailFactory factory)
    {
        var dialog = new ThumbnailCacheProgressWindow(factory);
        dialog.Opened += async (_, _) =>
        {
            dialog._timer.Start();
            await factory.CompleteAsync();
            dialog.Finish();
        };
        await dialog.ShowDialog(owner);
    }

    private void UpdateProgress()
    {
        var done = Math.Clamp(_total - _factory!.PendingCount, 0, _total);
        progressBar.Value = done;
        messageText.Text = $"サムネイルを登録しています… ({done} / {_total})";
    }

    private void Finish()
    {
        if (_finished)
            return;

        _finished = true;
        _timer.Stop();

        // 確認中に登録が終わった場合は、確認のメッセージも閉じる
        foreach (var window in OwnedWindows.ToArray())
            window.Close();
        Close();
    }

    private async void OnDiscardClick(object? sender, RoutedEventArgs e) => await ConfirmDiscardAsync();

    /// <summary>
    /// ×ボタンなどで閉じる場合も、破棄するかどうかを確認する
    /// </summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_finished || e.CloseReason == WindowCloseReason.OSShutdown)
            return;

        e.Cancel = true;
        await ConfirmDiscardAsync();
    }

    private async Task ConfirmDiscardAsync()
    {
        if (_confirming || _finished)
            return;

        _confirming = true;
        var result = await MessageBoxWindow.ShowOKCancel(
            this,
            "サムネイル登録が完了していません。残りのサムネイルを破棄しますか？",
            "サムネイルの登録",
            MessageBoxDefaultButton.Button2);
        _confirming = false;

        if (result != DialogResult.OK || _finished)
            return;

        _factory!.Discard();
        Finish();
    }
}
