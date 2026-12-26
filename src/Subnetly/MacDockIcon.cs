using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Subnetly;

[SupportedOSPlatform("macos")]
internal static class MacDockIcon
{
    // The Dock uses NSApplication's image, including when running outside a .app bundle.
    public static void Apply()
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("Subnetly.Assets.Subnetly.icns");
        if (stream is null) return;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var data = FromBytes(objc_getClass("NSData"), sel_registerName("dataWithBytes:length:"),
            bytes, (nuint)bytes.Length);
        var image = Send(Send(objc_getClass("NSImage"), sel_registerName("alloc")),
            sel_registerName("initWithData:"), data);
        if (image == 0) return;
        try
        {
            var app = Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
            SetImage(app, sel_registerName("setApplicationIconImage:"), image);
        }
        finally
        {
            Release(image, sel_registerName("release"));
        }
    }

    const string ObjC = "/usr/lib/libobjc.A.dylib";

    [DllImport(ObjC)]
    static extern nint objc_getClass(string name);
    [DllImport(ObjC)]
    static extern nint sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    static extern nint Send(nint receiver, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    static extern nint Send(nint receiver, nint selector, nint data);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    static extern nint FromBytes(nint receiver, nint selector, byte[] bytes, nuint length);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    static extern void SetImage(nint receiver, nint selector, nint image);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    static extern void Release(nint receiver, nint selector);
}
