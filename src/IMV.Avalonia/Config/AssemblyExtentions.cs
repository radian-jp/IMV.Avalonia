using System.Reflection;

namespace IMV.Config;

public static class AssemblyExtentions
{
    public static string Company(this Assembly asm)
    {
        var attr = asm.GetCustomAttribute<AssemblyCompanyAttribute>();
        return attr!=null ? attr.Company : String.Empty;
    }

    public static string Product(this Assembly asm)
    {
        var attr = asm.GetCustomAttribute<AssemblyProductAttribute>();
        return attr != null ? attr.Product : String.Empty;
    }
}
