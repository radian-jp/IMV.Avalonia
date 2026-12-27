using IMV.Media;

namespace IMV.Tests;

/// <summary>
/// 動画の音量と、LibVLC の音量の変換
/// </summary>
[TestClass]
public class VideoVolumeTests
{
    [TestMethod]
    [DataRow(0, 0)]
    [DataRow(1, 22)]
    [DataRow(51, 80)]
    [DataRow(100, 100)]
    public void 音量をLibVLCの音量に変換する(int volume, int expected)
        => Assert.AreEqual(expected, VideoPlayback.ToVlcVolume(volume));

    [TestMethod]
    [DataRow(0f, 0)]
    [DataRow(0.03f, 3)]
    [DataRow(0.5f, 50)]
    [DataRow(0.99f, 99)]
    [DataRow(1f, 100)]
    public void 音量ミキサーと同じ値になる(float mixer, int expected)
        => Assert.AreEqual(expected, VideoPlayback.FromVlcVolume(MathF.Cbrt(mixer)));

    [TestMethod]
    public void 音量ミキサーの1パーセントは0とみなす()
        => Assert.AreEqual(0, VideoPlayback.FromVlcVolume(MathF.Cbrt(0.01f)));
}
