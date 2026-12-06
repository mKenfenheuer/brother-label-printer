using System.Diagnostics;

namespace LabelPrinter.Printing;

/// <summary>An open, claimed USB connection to a Brother QL printer.</summary>
internal sealed class UsbPrinterConnection : IDisposable
{
    public const ushort BrotherVendorId = 0x04F9;
    private const int Interface = 0;
    private const byte EndpointOut = 0x02;
    private const byte EndpointIn = 0x81;

    private readonly StatusStream _status = new();
    private IntPtr _handle;
    private bool _claimed;

    private UsbPrinterConnection(IntPtr handle, string product, string serial)
    {
        _handle = handle;
        Product = product;
        Serial = serial;
    }

    public string Product { get; }

    public string Serial { get; }

    /// <summary>Lists all connected Brother QL printers. Names and serials are cached per USB address.</summary>
    public static List<UsbPrinterInfo> Enumerate(IntPtr context, ushort productId, Dictionary<string, UsbPrinterInfo> cache)
    {
        var result = new List<UsbPrinterInfo>();
        ForEachBrother(context, productId, (device, desc, key) =>
        {
            if (!cache.TryGetValue(key, out var info) || info.ProductId != desc.idProduct)
            {
                if (LibUsb.libusb_open(device, out var handle) != LibUsb.Success)
                {
                    // No permission: still report the device so the user sees why it cannot be used.
                    result.Add(new UsbPrinterInfo(key, desc.idProduct, $"Brother 0x{desc.idProduct:X4}", string.Empty, Accessible: false));
                    return false;
                }

                try
                {
                    info = new UsbPrinterInfo(key, desc.idProduct, ReadString(handle, desc.iProduct), ReadString(handle, desc.iSerialNumber));
                }
                finally
                {
                    LibUsb.libusb_close(handle);
                }

                cache[key] = info;
            }

            if (productId != 0 || info.Product.StartsWith("QL", StringComparison.OrdinalIgnoreCase))
            {
                result.Add(info);
            }

            return false;
        });
        return result;
    }

    /// <summary>Opens and claims the printer with the given id (serial number or USB address).</summary>
    public static UsbPrinterConnection? Open(IntPtr context, UsbPrinterInfo printer)
    {
        UsbPrinterConnection? connection = null;
        ForEachBrother(context, printer.ProductId, (device, desc, key) =>
        {
            if (key != printer.UsbKey)
            {
                return false;
            }

            var rc = LibUsb.libusb_open(device, out var handle);
            if (rc != LibUsb.Success)
            {
                throw new PrinterException("permission", $"libusb_open: {LibUsb.ErrorName(rc)}");
            }

            var serial = ReadString(handle, desc.iSerialNumber);
            if (printer.Serial.Length > 0 && serial != printer.Serial)
            {
                LibUsb.libusb_close(handle);
                return false;
            }

            connection = new UsbPrinterConnection(handle, printer.Product, serial);
            connection.Claim();
            return true;
        });
        return connection;
    }

    /// <summary>Calls <paramref name="visit"/> for each Brother device until it returns true.</summary>
    private static void ForEachBrother(IntPtr context, ushort productId, Func<IntPtr, LibUsb.DeviceDescriptor, string, bool> visit)
    {
        var count = LibUsb.libusb_get_device_list(context, out var list);
        if (count < 0)
        {
            throw new PrinterException("usb", $"libusb_get_device_list: {LibUsb.ErrorName((int)count)}");
        }

        try
        {
            for (var i = 0; i < count; i++)
            {
                var device = System.Runtime.InteropServices.Marshal.ReadIntPtr(list, i * IntPtr.Size);
                if (LibUsb.libusb_get_device_descriptor(device, out var desc) != LibUsb.Success || desc.idVendor != BrotherVendorId)
                {
                    continue;
                }

                if (productId != 0 && desc.idProduct != productId)
                {
                    continue;
                }

                var key = $"usb-{LibUsb.libusb_get_bus_number(device)}-{LibUsb.libusb_get_device_address(device)}";
                if (visit(device, desc, key))
                {
                    return;
                }
            }
        }
        finally
        {
            LibUsb.libusb_free_device_list(list, 1);
        }
    }

    private static string ReadString(IntPtr handle, byte index)
    {
        if (index == 0)
        {
            return string.Empty;
        }

        var buffer = new byte[128];
        var length = LibUsb.libusb_get_string_descriptor_ascii(handle, index, buffer, buffer.Length);
        return length > 0 ? System.Text.Encoding.ASCII.GetString(buffer, 0, length) : string.Empty;
    }

    private void Claim()
    {
        // On Linux the usblp kernel driver usually owns the printer; let libusb detach it.
        LibUsb.libusb_set_auto_detach_kernel_driver(_handle, 1);
        var rc = LibUsb.libusb_claim_interface(_handle, Interface);
        if (rc != LibUsb.Success)
        {
            Dispose();
            throw new PrinterException("busy", $"libusb_claim_interface: {LibUsb.ErrorName(rc)}");
        }

        _claimed = true;
    }

    public void Write(byte[] data, int timeoutMs = 15000)
    {
        var rc = LibUsb.libusb_bulk_transfer(_handle, EndpointOut, data, data.Length, out var written, (uint)timeoutMs);
        if (rc != LibUsb.Success || written != data.Length)
        {
            throw new PrinterException("usb", $"Write failed: {LibUsb.ErrorName(rc)} ({written}/{data.Length} bytes)");
        }
    }

    /// <summary>Sends as much of <paramref name="data"/> as the printer accepts within the timeout.</summary>
    /// <returns>The number of bytes sent; less than the length on timeout.</returns>
    public int WriteSome(byte[] data, int timeoutMs)
    {
        var rc = LibUsb.libusb_bulk_transfer(_handle, EndpointOut, data, data.Length, out var written, (uint)timeoutMs);
        if (rc == LibUsb.Success || rc == LibUsb.ErrorTimeout)
        {
            return written;
        }

        throw new PrinterException("usb", $"Write failed: {LibUsb.ErrorName(rc)} ({written}/{data.Length} bytes)");
    }

    /// <summary>Reads whatever the printer sends within the timeout (0 bytes on timeout).</summary>
    public int Read(byte[] buffer, int timeoutMs)
    {
        var rc = LibUsb.libusb_bulk_transfer(_handle, EndpointIn, buffer, buffer.Length, out var read, (uint)timeoutMs);
        if (rc == LibUsb.Success || rc == LibUsb.ErrorTimeout)
        {
            return read;
        }

        throw new PrinterException("usb", $"Read failed: {LibUsb.ErrorName(rc)}");
    }

    /// <summary>Discards stale status blocks left in the IN pipe.</summary>
    public void Drain()
    {
        var buffer = new byte[64];
        for (var i = 0; i < 10 && Read(buffer, 20) > 0; i++)
        {
        }

        _status.Clear();
    }

    /// <summary>
    /// Returns the next status block. Blocks that arrived together with an earlier one stay buffered
    /// for the next call instead of being lost.
    /// </summary>
    public PrinterStatus? ReadStatus(int timeoutMs)
    {
        if (_status.TryTake(out var status))
        {
            return status;
        }

        var buffer = new byte[64];
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            var read = Read(buffer, 100);
            _status.Append(buffer.AsSpan(0, read));
            if (_status.TryTake(out status))
            {
                return status;
            }
        }

        return null;
    }

    public PrinterStatus RequestStatus()
    {
        Drain();
        Write(QlRasterEncoder.StatusRequest(), 3000);
        return ReadStatus(3000) ?? throw new PrinterException("noStatus", "The printer did not answer the status request.");
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero)
        {
            return;
        }

        if (_claimed)
        {
            LibUsb.libusb_release_interface(_handle, Interface);
            _claimed = false;
        }

        LibUsb.libusb_close(_handle);
        _handle = IntPtr.Zero;
    }
}

/// <summary>A Brother printer found on the USB bus.</summary>
public sealed record UsbPrinterInfo(string UsbKey, ushort ProductId, string Product, string Serial, bool Accessible = true)
{
    /// <summary>Stable id: the serial number, or the USB address for printers without one.</summary>
    public string Id => Serial.Length > 0 ? Serial : UsbKey;
}

/// <summary>A printer problem; <see cref="Key"/> is a localization key (prefix "perr.").</summary>
public sealed class PrinterException(string key, string message) : Exception(message)
{
    public string Key { get; } = key;
}
