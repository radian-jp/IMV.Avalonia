namespace IMV.Common;

using IMV.Media;
using RadianTools.UI.Imaging;

public class IMVImageFactory
{
    public static IImageFactory Shared = new ImageFactoryGroup(
        new RsImageFactory(),
        new VideoImageFactory()
    );
}
