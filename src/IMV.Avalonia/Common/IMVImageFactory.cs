namespace IMV.Common;

using RadianTools.UI.Imaging;

public class IMVImageFactory
{
    public static IImageFactory Shared = new ImageFactoryGroup(
        new RsImageFactory(),
        new MFImageFactory()
    );
}
