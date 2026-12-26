using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Microsoft.VisualBasic;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace RadianTools.UI.Controls;

/// <summary>
/// メッセージボックスのボタン種別
/// </summary>
public enum MessageBoxButtons
{
    OK,
    YesNo,
    YesNoCancel,
    OKCancel,
    RetryCancel,
    AbortRetryIgnore
}

/// <summary>
/// メッセージボックスのアイコン種別
/// </summary>
public enum MessageBoxIcon
{
    None,
    Information,
    Warning,
    Error,
    Question
}

/// <summary>
/// メッセージボックスの戻り値
/// </summary>
public enum DialogResult
{
    None,
    OK,
    Yes,
    No,
    Cancel,
    Abort,
    Retry,
    Ignore
}

/// <summary>
/// メッセージボックスの既定ボタン
/// </summary>
public enum MessageBoxDefaultButton
{
    Button1,
    Button2,
    Button3
}

/// <summary>
/// メッセージボックスの画面
/// </summary>
public partial class MessageBoxWindow : Window
{
    /// <summary>
    /// ダイアログ選択結果
    /// </summary>
    public DialogResult Result { get; private set; } = DialogResult.None;

    /// <summary>
    /// デフォルトボタン
    /// </summary>
    private Button _defaultButtonTarget;

    /// <summary>
    /// // Escキーで実行するボタン
    /// </summary>
    private Button? _cancelButtonTarget;

    /// <summary>
    /// ボタンに対応するDialogResult
    /// </summary>
    private readonly Dictionary<Button, DialogResult> _buttonResults = new();

    /// <summary>
    /// メッセージボックスを表示する。
    /// </summary>
    /// <param name="owner">親ウィンドウ</param>
    /// <param name="message">メッセージ</param>
    /// <param name="title">タイトル</param>
    /// <param name="buttons">ボタン種別</param>
    /// <param name="icon">アイコン種別</param>
    /// <param name="defaultButton">既定ボタン</param>
    /// <returns>ボタン選択結果</returns>
    public static async Task<DialogResult> Show(
        Window owner,
        string message,
        string title,
        MessageBoxButtons buttons = MessageBoxButtons.OK,
        MessageBoxIcon icon = MessageBoxIcon.None,
        MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
    {
        var dialog = new MessageBoxWindow(
            message,
            title,
            buttons,
            icon,
            defaultButton);

        await dialog.ShowDialog(owner);

        return dialog.Result;
    }

    /// <summary>
    /// 情報メッセージボックスを表示する。
    /// </summary>
    /// <param name="owner">親ウィンドウ</param>
    /// <param name="message">メッセージ</param>
    /// <param name="title">タイトル</param>
    /// <returns>ボタン選択結果</returns>
    public static async Task<DialogResult> ShowInformation(
        Window owner,
        string message,
        string title)
    {
        return await Show(owner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>
    /// 警告メッセージボックスを表示する。
    /// </summary>
    /// <param name="owner">親ウィンドウ</param>
    /// <param name="message">メッセージ</param>
    /// <param name="title">タイトル</param>
    /// <returns>ボタン選択結果</returns>
    public static async Task<DialogResult> ShowWarning(
        Window owner,
        string message,
        string title)
    {
        return await Show(owner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    /// <summary>
    /// エラーメッセージボックスを表示する。
    /// </summary>
    /// <param name="owner">親ウィンドウ</param>
    /// <param name="message">メッセージ</param>
    /// <param name="title">タイトル</param>
    /// <returns>ボタン選択結果</returns>
    public static async Task<DialogResult> ShowError(
        Window owner,
        string message,
        string title)
    {
        return await Show(owner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    /// <summary>
    /// OKキャンセルメッセージボックスを表示する。
    /// </summary>
    /// <param name="owner">親ウィンドウ</param>
    /// <param name="message">メッセージ</param>
    /// <param name="title">タイトル</param>
    /// <returns>ボタン選択結果</returns>
    public static async Task<DialogResult> ShowOKCancel(
        Window owner,
        string message,
        string title,
        MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
    {
        return await Show(owner, message, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, defaultButton);
    }

    /// <summary>
    /// YesNoメッセージボックスを表示する。
    /// </summary>
    /// <param name="owner">親ウィンドウ</param>
    /// <param name="message">メッセージ</param>
    /// <param name="title">タイトル</param>
    /// <returns>ボタン選択結果</returns>
    public static async Task<DialogResult> ShowYesNo(
        Window owner,
        string message,
        string title,
        MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
    {
        return await Show(owner, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, defaultButton);
    }

    /// <summary>
    /// デザイン画面・Runtime Loader用
    /// </summary>
    public MessageBoxWindow()
    {
        InitializeComponent();

        _defaultButtonTarget = Button1;
    }

    /// <summary>
    /// メッセージボックスの初期化
    /// </summary>
    public MessageBoxWindow(
        string message,
        string title,
        MessageBoxButtons buttons,
        MessageBoxIcon icon,
        MessageBoxDefaultButton defaultButton) : this()
    {
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        IconText.Text = GetIconText(icon);

        InitializeTheme(icon);
        InitializeButtonStyle(buttons);
        InitializeDefaultButton(defaultButton);
    }

    /// <summary>
    /// アイコン文字列取得
    /// </summary>
    private static string GetIconText(MessageBoxIcon icon)
    {
        return icon switch
        {
            MessageBoxIcon.Information => "ℹ",
            MessageBoxIcon.Warning => "⚠️",
            MessageBoxIcon.Error => "❌",
            MessageBoxIcon.Question => "❓",
            _ => string.Empty
        };
    }

    /// <summary>
    /// ボタン表示設定
    /// </summary>
    private void InitializeButtonStyle(MessageBoxButtons buttons)
    {
        // すべて非表示
        Button1.IsVisible = false;
        Button2.IsVisible = false;
        Button3.IsVisible = false;

        switch (buttons)
        {
            case MessageBoxButtons.OK:
                SetButton(Button1, "OK", DialogResult.OK);
                break;

            case MessageBoxButtons.YesNo:
                SetButton(Button1, "はい", DialogResult.Yes);
                SetButton(Button2, "いいえ", DialogResult.No);
                break;

            case MessageBoxButtons.YesNoCancel:
                SetButton(Button1, "はい", DialogResult.Yes);
                SetButton(Button2, "いいえ", DialogResult.No);
                SetButton(Button3, "キャンセル", DialogResult.Cancel);
                break;

            case MessageBoxButtons.OKCancel:
                SetButton(Button1, "OK", DialogResult.OK);
                SetButton(Button2, "キャンセル", DialogResult.Cancel);
                break;

            case MessageBoxButtons.RetryCancel:
                SetButton(Button1, "再試行", DialogResult.Retry);
                SetButton(Button2, "キャンセル", DialogResult.Cancel);
                break;

            case MessageBoxButtons.AbortRetryIgnore:
                SetButton(Button1, "中止", DialogResult.Abort);
                SetButton(Button2, "再試行", DialogResult.Retry);
                SetButton(Button3, "無視", DialogResult.Ignore);
                break;
        }
        
        _cancelButtonTarget = buttons switch
        {
            MessageBoxButtons.OKCancel => Button2,
            MessageBoxButtons.YesNo => Button2,
            MessageBoxButtons.YesNoCancel => Button3,
            MessageBoxButtons.RetryCancel => Button2,
            _ => null
        };
    }

    /// <summary>
    /// 既定ボタンの設定
    /// </summary>
    private void InitializeDefaultButton(MessageBoxDefaultButton defaultButton)
    {
        _defaultButtonTarget = defaultButton switch
        {
            MessageBoxDefaultButton.Button1 => Button1,
            MessageBoxDefaultButton.Button2 => Button2,
            MessageBoxDefaultButton.Button3 => Button3,
            _ => Button1
        };

        _defaultButtonTarget.IsDefault = true;
        _defaultButtonTarget.Focus();
    }

    /// <summary>
    /// アイコン種別に応じたテーマ設定
    /// </summary>
    private void InitializeTheme(MessageBoxIcon icon)
    {
        string themeClass = icon.ToString().ToLower();

        Classes.Add(themeClass);
    }

    /// <summary>
    /// ボタン設定
    /// </summary>
    private void SetButton(
        Button button,
        string text,
        DialogResult result)
    {
        button.Content = text;
        button.IsVisible = true;

        _buttonResults[button] = result;

        button.Click += (_, _) =>
        {
            Result = result;
            Close();
        };
    }

    /// <summary>
    /// ウィンドウオープン時
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void OnOpened(object? sender, EventArgs e)
    {
        _defaultButtonTarget.Focus();
    }

    /// <summary>
    /// キーボード操作
    /// </summary>
    /// <remarks>
    /// Enterの処理はAvaloniaに任せている
    /// </remarks>
    private async void OnKeyDown(
        object? sender,
        KeyEventArgs e)
    {
        // 左矢印
        if (e.Key == Key.Left)
        {
            MoveButtonFocus(true);
            e.Handled = true;
            return;
        }

        // 右矢印
        if (e.Key == Key.Right)
        {
            MoveButtonFocus(false);
            e.Handled = true;
            return;
        }

        // Escキー
        if (e.Key == Key.Escape)
        {
            if (_cancelButtonTarget != null)
            {
                Result = GetButtonResult(_cancelButtonTarget);
            }
            else
            {
                Result = DialogResult.None;
            }

            Close();

            e.Handled = true;
            return;
        }

        // Ctrl+C
        if (e.Key == Key.C &&
            e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            string buttonText = string.Join(
                "    ",
                new[] { Button1, Button2, Button3 }
                    .Where(b => b.IsVisible)
                    .Select(b => b.Content?.ToString()));

            string copyText =
                $"""
                ---------------------------
                {Title}
                ---------------------------
                {MessageText.Text}
                ---------------------------
                {buttonText}
                ---------------------------
                """;

            var clipboard =
                TopLevel.GetTopLevel(this)?.Clipboard;

            if (clipboard != null)
            {
                await clipboard.SetTextAsync(copyText);
            }

            e.Handled = true;
        }
    }

    /// <summary>
    /// 閉じるボタン
    /// </summary>
    private void ButtonClose_Click(
        object? sender,
        RoutedEventArgs e)
    {
        Result = DialogResult.None;
        Close();
    }

    /// <summary>
    /// タイトルバーのドラッグ
    /// </summary>
    private void TitleBar_PointerPressed(
        object? sender,
        PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    /// <summary>
    /// 矢印キーによるボタンフォーカス移動
    /// </summary>
    /// <param name="forward">次方向へ移動</param>
    private void MoveButtonFocus(bool forward)
    {
        var buttons = new[] { Button1, Button2, Button3 }
            .Where(b => b.IsVisible && b.IsEnabled)
            .ToArray();

        if (buttons.Length <= 1)
            return;

        int currentIndex = Array.IndexOf(
            buttons,
            buttons.FirstOrDefault(b => b.IsFocused));

        if (currentIndex < 0)
            currentIndex = 0;

        int nextIndex =
            (currentIndex + (forward ? 1 : -1) + buttons.Length)
            % buttons.Length;

        buttons[nextIndex].Focus();
    }

    /// <summary>
    /// ボタンの戻り値を取得
    /// </summary>
    private DialogResult GetButtonResult(Button button)
    {
        return _buttonResults.TryGetValue(
            button,
            out var result)
            ? result
            : DialogResult.None;
    }
}
