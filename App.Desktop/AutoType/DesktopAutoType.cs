using System;
using Kavra.Services.AutoType;

namespace Kavra.Desktop.AutoType;

internal static class DesktopAutoType
{
    /// <summary>Monta o auto-type da plataforma atual; null se não houver como digitar (ex.: Linux sem D-Bus).</summary>
    public static AutoTypePlatform? Create()
    {
        if (OperatingSystem.IsWindows())
            return new AutoTypePlatform(new WindowsKeyInjector(), new WindowsActiveWindow(), new WindowsHotkey());
        if (OperatingSystem.IsLinux() && PortalConnection.IsBusAvailable())
            return new AutoTypePlatform(new PortalKeyInjector(), null, new PortalGlobalShortcut());
        if (OperatingSystem.IsMacOS())
            return new AutoTypePlatform(new MacKeyInjector(), new MacActiveWindow(), new MacHotkey());
        return null;
    }
}
