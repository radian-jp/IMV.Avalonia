namespace IMV.State;

/// <summary>
/// ページの表示の要求を、1つずつ順に処理する。表示中に次の要求が来た場合は、最後のものだけを覚えておき、途中のページは飛ばす。
/// </summary>
/// <remarks>
/// 画像の展開は途中で止められないため、連続した操作で展開がいくつも同時に走らないようにする。画面のスレッドから使うこと
/// </remarks>
/// <param name="show">ページを表示する処理。表示し終わるまで待てること</param>
public sealed class PageRequestQueue(Func<int, Task> show)
{
    private bool _running;

    /// <summary>まだ処理を始めていない要求。ない場合は null</summary>
    public int? Next { get; private set; }

    /// <summary>
    /// ページの表示を要求する。何も表示中でなければ、すぐに始める。
    /// </summary>
    public async Task RequestAsync(int index)
    {
        Next = index;
        if (_running)
            return;

        _running = true;
        try
        {
            while (Next is { } next)
            {
                Next = null;
                await show(next);
            }
        }
        finally
        {
            _running = false;
        }
    }

    /// <summary>
    /// まだ始めていない要求を取り消す。
    /// </summary>
    public void Clear() => Next = null;
}
