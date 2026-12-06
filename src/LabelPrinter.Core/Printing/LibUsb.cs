using System.Reflection;
using System.Runtime.InteropServices;

namespace LabelPrinter.Printing;

/// <summary>
/// Minimal P/Invoke binding for libusb-1.0. Only the calls needed to talk to a
/// Brother QL printer over its bulk endpoints are declared.
/// </summary>
internal static class LibUsb
{
    private const string Lib = "libusb-1.0";
    private static int _resolverInstalled;

    public const int Success = 0;
    public const int ErrorTimeout = -7;

    /// <summary>Installs a resolver that finds libusb in the usual Homebrew and Linux locations.</summary>
    public static void InstallResolver(string? explicitPath)
    {
        if (Interlocked.Exchange(ref _resolverInstalled, 1) == 1)
        {
            return;
        }

        NativeLibrary.SetDllImportResolver(typeof(LibUsb).Assembly, (name, assembly, searchPath) =>
        {
            if (name != Lib)
            {
                return IntPtr.Zero;
            }

            foreach (var candidate in Candidates(explicitPath))
            {
                if (NativeLibrary.TryLoad(candidate, out var handle))
                {
                    return handle;
                }
            }

            return IntPtr.Zero;
        });
    }

    private static IEnumerable<string> Candidates(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            yield return explicitPath;
        }

        if (OperatingSystem.IsMacOS())
        {
            yield return "/opt/homebrew/lib/libusb-1.0.0.dylib";
            yield return "/usr/local/lib/libusb-1.0.0.dylib";
            yield return "/opt/local/lib/libusb-1.0.0.dylib";
            yield return "libusb-1.0.0.dylib";
            yield return "libusb-1.0.dylib";
        }
        else if (OperatingSystem.IsWindows())
        {
            yield return "libusb-1.0.dll";
        }
        else
        {
            yield return "libusb-1.0.so.0";
            yield return "libusb-1.0.so";
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceDescriptor
    {
        public byte bLength;
        public byte bDescriptorType;
        public ushort bcdUSB;
        public byte bDeviceClass;
        public byte bDeviceSubClass;
        public byte bDeviceProtocol;
        public byte bMaxPacketSize0;
        public ushort idVendor;
        public ushort idProduct;
        public ushort bcdDevice;
        public byte iManufacturer;
        public byte iProduct;
        public byte iSerialNumber;
        public byte bNumConfigurations;
    }

    [DllImport(Lib)] public static extern int libusb_init(out IntPtr ctx);
    [DllImport(Lib)] public static extern void libusb_exit(IntPtr ctx);
    [DllImport(Lib)] public static extern nint libusb_get_device_list(IntPtr ctx, out IntPtr list);
    [DllImport(Lib)] public static extern void libusb_free_device_list(IntPtr list, int unrefDevices);
    [DllImport(Lib)] public static extern int libusb_get_device_descriptor(IntPtr dev, out DeviceDescriptor desc);
    [DllImport(Lib)] public static extern byte libusb_get_bus_number(IntPtr dev);
    [DllImport(Lib)] public static extern byte libusb_get_device_address(IntPtr dev);
    [DllImport(Lib)] public static extern int libusb_open(IntPtr dev, out IntPtr handle);
    [DllImport(Lib)] public static extern void libusb_close(IntPtr handle);
    [DllImport(Lib)] public static extern int libusb_get_string_descriptor_ascii(IntPtr handle, byte index, byte[] data, int length);
    [DllImport(Lib)] public static extern int libusb_set_auto_detach_kernel_driver(IntPtr handle, int enable);
    [DllImport(Lib)] public static extern int libusb_claim_interface(IntPtr handle, int interfaceNumber);
    [DllImport(Lib)] public static extern int libusb_release_interface(IntPtr handle, int interfaceNumber);
    [DllImport(Lib)] public static extern int libusb_bulk_transfer(IntPtr handle, byte endpoint, byte[] data, int length, out int transferred, uint timeout);
    [DllImport(Lib)] private static extern IntPtr libusb_error_name(int code);

    public static string ErrorName(int code)
    {
        try
        {
            return Marshal.PtrToStringAnsi(libusb_error_name(code)) ?? code.ToString();
        }
        catch
        {
            return code.ToString();
        }
    }
}
