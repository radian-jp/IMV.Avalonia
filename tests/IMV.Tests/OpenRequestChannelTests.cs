using System.Collections.Concurrent;
using IMV.State;

namespace IMV.Tests;

[TestClass]
public class OpenRequestChannelTests
{
    private readonly string _name = $"IMV.Tests.{Guid.NewGuid():N}";
    private readonly BlockingCollection<string> _received = [];

    private string Take()
    {
        Assert.IsTrue(_received.TryTake(out var path, TimeSpan.FromSeconds(10)));
        return path!;
    }

    private bool SendOrListen(string? path, out OpenRequestChannel? channel)
        => OpenRequestChannel.SendOrListen(path, out channel, _name);

    [TestMethod]
    public void 起動中のものがなければ受け付けを始めあれば渡す()
    {
        Assert.IsFalse(SendOrListen(@"C:\1.png", out var channel));
        using (channel)
        {
            // 画面の準備ができる前に渡されたものも、後で受け取る
            Assert.IsTrue(SendOrListen(@"C:\写真 😀\2.png", out var none));
            Assert.IsNull(none);
            channel!.Start(_received.Add);
            Assert.AreEqual(@"C:\写真 😀\2.png", Take());

            var length = new string('あ', 30000);
            Assert.IsTrue(SendOrListen(length, out _));
            Assert.AreEqual(length, Take());

            // ファイルを渡さずに起動した場合は、もう1つ起動する
            Assert.IsFalse(SendOrListen(null, out var second));
            second!.Dispose();
            Assert.IsNotNull(second);
        }

        // 終了した後は、送った側で開く
        Assert.IsFalse(SendOrListen(@"C:\3.png", out channel));
        Assert.IsNotNull(channel);
        channel.Dispose();
    }

    [TestMethod]
    public void 同時に起動しても1つだけが受け付ける()
    {
        var channels = new ConcurrentBag<OpenRequestChannel>();
        var threads = Enumerable.Range(0, 8).Select(i => new Thread(() =>
        {
            if (!SendOrListen(i.ToString(), out var channel))
            {
                channels.Add(channel!);
                channel!.Start(_received.Add);
            }
        })).ToList();
        threads.ForEach(x => x.Start());
        threads.ForEach(x => x.Join());

        Assert.HasCount(1, channels);
        Assert.HasCount(7, Enumerable.Range(0, 7).Select(_ => Take()).Distinct().ToList());
        channels.Single().Dispose();
    }
}
