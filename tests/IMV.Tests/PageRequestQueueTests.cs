using IMV.State;

namespace IMV.Tests;

/// <summary>ページの表示の要求の順番</summary>
[TestClass]
public class PageRequestQueueTests
{
    private readonly List<int> _started = [];
    private TaskCompletionSource _shown = new();
    private PageRequestQueue _queue = null!;

    [TestInitialize]
    public void Initialize() => _queue = new PageRequestQueue(index =>
    {
        _started.Add(index);
        _shown = new TaskCompletionSource();
        return _shown.Task;
    });

    [TestMethod]
    public void 表示中でなければすぐに始める()
    {
        var first = _queue.RequestAsync(1);
        CollectionAssert.AreEqual(new[] { 1 }, _started);
        _shown.SetResult();
        Assert.IsTrue(first.IsCompletedSuccessfully);

        _ = _queue.RequestAsync(2);
        CollectionAssert.AreEqual(new[] { 1, 2 }, _started);
    }

    [TestMethod]
    public void 表示中の要求は最後のものだけを表示する()
    {
        var first = _queue.RequestAsync(1);
        for (var i = 2; i <= 9; i++)
            _ = _queue.RequestAsync(i);
        CollectionAssert.AreEqual(new[] { 1 }, _started, "同時に始めない");
        Assert.AreEqual(9, _queue.Next);

        _shown.SetResult();
        CollectionAssert.AreEqual(new[] { 1, 9 }, _started);
        Assert.IsNull(_queue.Next);

        _shown.SetResult();
        Assert.IsTrue(first.IsCompletedSuccessfully);
        CollectionAssert.AreEqual(new[] { 1, 9 }, _started);
    }

    [TestMethod]
    public void 取り消した要求は表示しない()
    {
        _ = _queue.RequestAsync(1);
        _ = _queue.RequestAsync(2);
        _queue.Clear();
        _shown.SetResult();
        CollectionAssert.AreEqual(new[] { 1 }, _started);
    }

    [TestMethod]
    public async Task 表示に失敗しても次の要求を受け付ける()
    {
        var first = _queue.RequestAsync(1);
        _shown.SetException(new IOException());
        await Assert.ThrowsAsync<IOException>(() => first);

        _ = _queue.RequestAsync(2);
        CollectionAssert.AreEqual(new[] { 1, 2 }, _started);
    }
}
