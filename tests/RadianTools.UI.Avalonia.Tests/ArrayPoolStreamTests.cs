using RadianTools.UI.Memory;
using System.Buffers;

namespace RadianTools.UI.Tests;

/// <summary>再利用されるバッファーを使ったストリーム</summary>
[TestClass]
public class ArrayPoolStreamTests
{
    /// <summary>要求より大きく、前の内容（0xFF）が残ったバッファーを貸し出し、返却を記録する。</summary>
    private sealed class DirtyPool : ArrayPool<byte>
    {
        public List<byte[]> Rented { get; } = [];

        public List<byte[]> Returned { get; } = [];

        public override byte[] Rent(int minimumLength)
        {
            var buffer = new byte[minimumLength + 16];
            Array.Fill(buffer, (byte)0xFF);
            Rented.Add(buffer);
            return buffer;
        }

        public override void Return(byte[] array, bool clearArray = false) => Returned.Add(array);
    }

    private static ArrayPoolStream Create(DirtyPool pool, params byte[] data)
    {
        var stream = new ArrayPoolStream(pool, data.Length);
        stream.Write(data);
        stream.Position = 0;
        return stream;
    }

    [TestMethod]
    public void 借りたバッファーの余りは読み取らない()
    {
        using var stream = Create(new DirtyPool(), 1, 2, 3, 4, 5);
        Assert.AreEqual(5, stream.Length);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4, 5 }, stream.Span.ToArray());

        var copy = new MemoryStream();
        stream.CopyTo(copy);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4, 5 }, copy.ToArray());
        Assert.AreEqual(-1, stream.ReadByte());
    }

    [TestMethod]
    public void 配列の途中に読み取る()
    {
        using var stream = Create(new DirtyPool(), 1, 2, 3);
        var buffer = new byte[6];
        Assert.AreEqual(2, stream.Read(buffer, 1, 2));
        Assert.AreEqual(1, stream.Read(buffer, 4, 2));
        Assert.AreEqual(0, stream.Read(buffer, 0, 6));
        CollectionAssert.AreEqual(new byte[] { 0, 1, 2, 0, 3, 0 }, buffer);

        Assert.ThrowsExactly<ArgumentException>(() => stream.Read(buffer, 5, 2));
    }

    [TestMethod]
    public void 長さを超える書き込みは切り捨てる()
    {
        var pool = new DirtyPool();
        using var stream = new ArrayPoolStream(pool, 3);
        stream.Write([9, 1, 2, 9], 1, 2);
        stream.Write([3, 4, 5]);
        Assert.AreEqual(3, stream.Position);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, stream.Span.ToArray());
        Assert.AreEqual(0xFF, pool.Rented[0][3]);
    }

    [TestMethod]
    [DataRow(2, SeekOrigin.Begin, 2)]
    [DataRow(1, SeekOrigin.Current, 4)]
    [DataRow(-1, SeekOrigin.End, 4)]
    [DataRow(-9, SeekOrigin.Current, 0)]
    [DataRow(9, SeekOrigin.Begin, 5)]
    public void 位置の移動は範囲内に収める(int offset, SeekOrigin origin, int expected)
    {
        using var stream = Create(new DirtyPool(), 0, 1, 2, 3, 4);
        stream.Position = 3;
        Assert.AreEqual(expected, stream.Seek(offset, origin));
        Assert.AreEqual(expected, stream.Position);
        Assert.AreEqual(expected < 5 ? expected : -1, stream.ReadByte());
    }

    /// <summary>2回返却すると、同じバッファーが別々の処理に貸し出され、画像の内容が混ざる。</summary>
    [TestMethod]
    public void バッファーは1回だけ返却する()
    {
        var pool = new DirtyPool();
        var stream = Create(pool, 1, 2, 3);
        Assert.IsEmpty(pool.Returned);

        stream.Dispose();
        stream.Dispose();
        Assert.HasCount(1, pool.Returned);
        Assert.AreSame(pool.Rented[0], pool.Returned[0]);
        Assert.IsEmpty(stream.Buffer);
    }

    [TestMethod]
    public void ほかのデータから作る()
    {
        var source = new MemoryStream([0, 1, 2, 3, 4]) { Position = 1 };
        using (var stream = new ArrayPoolStream(source, 3))
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, stream.Span.ToArray());
        Assert.AreEqual(4, source.Position);

        byte[] data = [5, 6];
        using (var stream = new ArrayPoolStream(data.AsSpan()))
        {
            data[0] = 0;
            CollectionAssert.AreEqual(new byte[] { 5, 6 }, stream.Span.ToArray());
        }

        using (var stream = new ArrayPoolStream(new MemoryStream(), 0))
            Assert.AreEqual(-1, stream.ReadByte());

        // 途中で終わるデータ
        Assert.ThrowsExactly<EndOfStreamException>(() => new ArrayPoolStream(new MemoryStream([1, 2]), 3));
    }

    [TestMethod]
    public void 末尾より後ろでは読み書きしない()
    {
        using var stream = Create(new DirtyPool(), 1, 2, 3);
        foreach (var position in new[] { 5, long.MaxValue })
        {
            stream.Position = position;
            Assert.AreEqual(0, stream.Read(new byte[2], 0, 2));
            Assert.AreEqual(0, stream.Read(new byte[2].AsSpan()));
            stream.Write([9], 0, 1);
            stream.Write([9]);
            Assert.AreEqual(position, stream.Position);
        }
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, stream.Span.ToArray());

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => stream.Position = -1);
    }

    [TestMethod]
    public void 破棄した後は使用できない()
    {
        var stream = Create(new DirtyPool(), 1, 2, 3);
        stream.Dispose();
        Assert.IsFalse(stream.CanRead || stream.CanSeek || stream.CanWrite);

        Action[] actions =
        [
            () => _ = stream.Read(new byte[2], 0, 2),
            () => _ = stream.Read(new byte[2].AsSpan()),
            () => stream.Write([1], 0, 1),
            () => stream.Write([1]),
            () => stream.Seek(0, SeekOrigin.Begin),
            () => stream.Position = 0,
            () => _ = stream.Position,
            () => _ = stream.Length,
            () => _ = stream.Span.Length
        ];
        foreach (var action in actions)
            Assert.ThrowsExactly<ObjectDisposedException>(action);
    }
}
