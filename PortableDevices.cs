using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Twin;

// The devices as Windows gives them (Windows Portable Devices, which speaks MTP and PTP): COM, nothing of Twin's own rules. The vtables are those of the type library
// in PortableDeviceApi.dll. Opened for reading only. The objects are free-threaded.
internal sealed class PortableDevices : IDeviceLink
{
    private readonly Dictionary<string, IPortableDevice> _open = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<(string Id, string Name)> Present()
    {
        var all = new List<(string, string)>(); IPortableDeviceManager m;
        try { m = (IPortableDeviceManager)Make(ManagerClass)!; } catch (Exception ex) when (ex is COMException or InvalidCastException) { return all; }      // (a Windows without its media features)
        if (m == null) return all;
        try
        {
            m.RefreshDeviceList();
            uint n = 0;
            if (m.GetDevices(null, ref n) < 0 || n == 0) return all;
            var ids = new IntPtr[n];
            if (m.GetDevices(ids, ref n) < 0) return all;
            foreach (var id in ids.Take((int)n).Select(Taken).Where(DeviceNotice.IsDevice)) all.Add((id, NameOf(m, id)));
        }
        finally { Marshal.ReleaseComObject(m); }
        return all;
    }

    private static string NameOf(IPortableDeviceManager m, string id)
    {
        foreach (bool friendly in new[] { true, false })
        {
            uint n = 0; int Ask(char[]? to) => friendly ? m.GetDeviceFriendlyName(id, to, ref n) : m.GetDeviceDescription(id, to, ref n);
            if (Ask(null) < 0 || n <= 1) continue;
            var text = new char[n];
            if (Ask(text) >= 0 && new string(text).TrimEnd('\0').Trim() is { Length: > 0 } name) return name;
        }
        return "";
    }

    public IReadOnlyList<DeviceItem> Children(string device, string? parent)
    {
        Check(Opened(device).Content(out var content));
        var all = new List<DeviceItem>();
        try
        {
            Check(content.Properties(out var props)); Check(content.EnumObjects(0, parent ?? "DEVICE", null, out var list));
            var keys = Keys(Name, ContentType, IsHidden, Size, FileName, DateCreated, DateModified, DateAuthored, Category);
            try
            {
                var ids = new IntPtr[64];
                while (true)
                {
                    uint got = 0;
                    Check(list.Next((uint)ids.Length, ids, ref got));
                    if (got == 0) break;
                    foreach (var id in ids.Take((int)got).Select(Taken).ToList())
                        if (props.GetValues(id, keys, out var v) >= 0) try { if (Item(id, v, parent == null) is { } i) all.Add(i); } finally { Marshal.ReleaseComObject(v); }
                }
            }
            finally { Release(keys, list, props); }
        }
        finally { Release(content); }
        return all;
    }

    // storage: only the storages of the device are wanted, not its other functions.
    internal static DeviceItem? Item(string id, IPortableDeviceValues v, bool storage)
    {
        var type = Id(v, ContentType);
        if (storage && Id(v, Category) != Storage) return null;
        bool dir = type == Folder || type == Functional;
        string name = Text(v, Name), file = Text(v, FileName);
        var modified = Date(v, DateModified); var made = Date(v, DateAuthored);
        if (made == default) made = Date(v, DateCreated);
        Key hidden = IsHidden, bytes = Size;
        return new(id, storage || file.Length == 0 ? name.Length > 0 ? name : file : file, dir, dir || v.GetUnsignedLargeIntegerValue(ref bytes, out var size) < 0 || size == uint.MaxValue /* an old device: 4 GB and more */ ? -1 : (long)size,
            modified != default ? modified : made, made, v.GetBoolValue(ref hidden, out int h) >= 0 && h != 0);
    }

    public Stream Open(string device, DeviceItem file) => new DeviceStream(Resource(device, file.Id, Default), file.Size);

    public byte[]? Thumbnail(string device, string id)
    {
        IStream s;
        try { s = Resource(device, id, Small); } catch (Exception) { return null; }
        using var from = new DeviceStream(s, -1); using var all = new MemoryStream();
        from.CopyTo(all);
        return all.Length == 0 ? null : all.ToArray();
    }

    private IStream Resource(string device, string id, Key what)
    {
        Check(Opened(device).Content(out var content));
        try
        {
            Check(content.Transfer(out var res));
            try { uint best = 0; Check(res.GetStream(id, ref what, 0 /* STGM_READ */, ref best, out var s)); return s; }
            finally { Release(res); }
        }
        finally { Release(content); }
    }

    private IPortableDevice Opened(string device)
    {
        lock (_open)
        {
            if (_open.TryGetValue(device, out var d)) return d;
            d = (IPortableDevice)Make(DeviceClass)!; var who = Values();
            try
            {
                Put(ClientName, "Twin"); Number(ClientMajor, 1); Number(ClientMinor, 0); Number(ClientRevision, 0);
                Number(ClientSecurity, 0x20000 /* SECURITY_IMPERSONATION */); Number(ClientAccess, 0x80000000 /* GENERIC_READ */);
                Check(d.Open(device, who));
            }
            catch { Release(d); throw; }
            finally { Release(who); }
            return _open[device] = d;
            void Put(Key k, string text) => Check(who.SetStringValue(ref k, text));
            void Number(Key k, uint n) => Check(who.SetUnsignedIntegerValue(ref k, n));
        }
    }

    // (not released: another thread may be reading from it; the garbage collector does it)
    public void Drop(string device) { lock (_open) _open.Remove(device); }

    // ---- small things -----------------------------------------------------------------------------------------------
    private static object? Make(Guid id) => Type.GetTypeFromCLSID(id) is { } t ? Activator.CreateInstance(t) : null;
    internal static IPortableDeviceValues Values() => (IPortableDeviceValues)Make(ValuesClass)!;
    internal static IPortableDeviceKeyCollection Keys(params Key[] keys)
    {
        var all = (IPortableDeviceKeyCollection)Make(KeysClass)!;
        for (int i = 0; i < keys.Length; i++) Check(all.Add(ref keys[i]));
        return all;
    }
    private static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr, new IntPtr(-1)); }
    private static void Release(params object?[] all) { foreach (var o in all) if (o != null) Marshal.ReleaseComObject(o); }
    private static string Taken(IntPtr p) { var s = Marshal.PtrToStringUni(p) ?? ""; Marshal.FreeCoTaskMem(p); return s; }

    private static string Text(IPortableDeviceValues v, Key k) => v.GetStringValue(ref k, out var p) >= 0 && p != 0 ? Taken(p).Trim() : "";
    private static Guid Id(IPortableDeviceValues v, Key k) => v.GetGuidValue(ref k, out var g) >= 0 ? g : default;

    // A date of a device is the time its clock showed.
    private static DateTime Date(IPortableDeviceValues v, Key k)
    {
        if (v.GetValue(ref k, out var p) < 0) return default;
        try { return p.Kind == 7 /* VT_DATE */ && p.Number is > 1 and < 2958465 ? DateTime.SpecifyKind(DateTime.FromOADate(p.Number), DateTimeKind.Local) : default; }
        finally { PropVariantClear(ref p); }
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Key(string set, uint id) { public Guid Set = new(set); public uint Id = id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] internal struct Variant { [FieldOffset(0)] public ushort Kind; [FieldOffset(8)] public double Number; }
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant v);

    // ---- PortableDevice.h -------------------------------------------------------------------------------------------
    private static readonly Guid ManagerClass = new("0af10cec-2ecd-4b92-9581-34f6ae0637f3"), DeviceClass = new("f7c0039a-4762-488a-b4b3-760ef9a1ba9b") /* PortableDeviceFTM */,
        ValuesClass = new("0c15d503-d017-47ce-9016-7b3f978721cc"), KeysClass = new("de2d022d-2480-43be-97f0-d1fa2cf98f4f");
    internal static readonly Guid Folder = new("27e2e392-a111-48e0-ab0c-e17705a05f85"), Functional = new("99ed0160-17ff-4c44-9d98-1d7a6f941921"), Storage = new("23f05bbc-15de-4c2a-a55b-a9af5ce412ef");
    private const string Object = "ef6b490d-5cd8-437a-affc-da8b60ee4a3c", Client = "204d9f0c-2292-4080-9f42-40664e70f859";
    internal static readonly Key Name = new(Object, 4), ContentType = new(Object, 7), IsHidden = new(Object, 9), Size = new(Object, 11), FileName = new(Object, 12),
        DateCreated = new(Object, 18), DateModified = new(Object, 19), DateAuthored = new(Object, 20), Category = new("8f052d93-abca-4fc5-a5ac-b01df4dbe598", 2);
    private static readonly Key Default = new("e81e79be-34f0-41bf-b53f-f1a06ae87842", 0), Small = new("c7c407ba-98fa-46b5-9960-23fec124cfde", 0);
    private static readonly Key ClientName = new(Client, 2), ClientMajor = new(Client, 3), ClientMinor = new(Client, 4), ClientRevision = new(Client, 5), ClientSecurity = new(Client, 8), ClientAccess = new(Client, 9);

    [ComImport, Guid("a1567595-4c2f-4574-a6fa-ecef917b9a40"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceManager
    {
        [PreserveSig] int GetDevices([In, Out, MarshalAs(UnmanagedType.LPArray)] IntPtr[]? ids, ref uint count);
        [PreserveSig] int RefreshDeviceList();
        [PreserveSig] int GetDeviceFriendlyName([MarshalAs(UnmanagedType.LPWStr)] string id, [In, Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[]? name, ref uint count);
        [PreserveSig] int GetDeviceDescription([MarshalAs(UnmanagedType.LPWStr)] string id, [In, Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[]? name, ref uint count);
    }

    [ComImport, Guid("625e2df8-6392-4cf0-9ad1-3cfa5f17775c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDevice
    {
        [PreserveSig] int Open([MarshalAs(UnmanagedType.LPWStr)] string id, IPortableDeviceValues client);
        void SendCommand();
        [PreserveSig] int Content(out IPortableDeviceContent content);
    }

    [ComImport, Guid("6a96ed84-7c73-4480-9938-bf5af477d426"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceContent
    {
        [PreserveSig] int EnumObjects(uint flags, [MarshalAs(UnmanagedType.LPWStr)] string parent, IPortableDeviceValues? filter, out IEnumPortableDeviceObjectIDs list);
        [PreserveSig] int Properties(out IPortableDeviceProperties props);
        [PreserveSig] int Transfer(out IPortableDeviceResources resources);
    }

    [ComImport, Guid("10ece955-cf41-4728-bfa0-41eedf1bbf19"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEnumPortableDeviceObjectIDs { [PreserveSig] int Next(uint count, [In, Out, MarshalAs(UnmanagedType.LPArray)] IntPtr[] ids, ref uint got); }

    [ComImport, Guid("7f6d695c-03df-4439-a809-59266beee3a6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceProperties
    {
        void GetSupportedProperties(); void GetPropertyAttributes();
        [PreserveSig] int GetValues([MarshalAs(UnmanagedType.LPWStr)] string id, IPortableDeviceKeyCollection keys, out IPortableDeviceValues values);
    }

    [ComImport, Guid("fd8878ac-d841-4d17-891c-e6829cdb6934"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceResources
    {
        void GetSupportedResources(); void GetResourceAttributes();
        [PreserveSig] int GetStream([MarshalAs(UnmanagedType.LPWStr)] string id, ref Key what, uint mode, ref uint best, out IStream stream);
    }

    [ComImport, Guid("dada2357-e0ad-492e-98db-dd61c53ba353"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceKeyCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out Key key);
        [PreserveSig] int Add(ref Key key);
    }

    [ComImport, Guid("6848f6f2-3155-4f86-b6f5-263eeeab3143"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPortableDeviceValues
    {
        [PreserveSig] int GetCount(out uint count);
        void GetAt();
        [PreserveSig] int SetValue(ref Key key, ref Variant value);
        [PreserveSig] int GetValue(ref Key key, out Variant value);
        [PreserveSig] int SetStringValue(ref Key key, [MarshalAs(UnmanagedType.LPWStr)] string value);
        [PreserveSig] int GetStringValue(ref Key key, out IntPtr value);
        [PreserveSig] int SetUnsignedIntegerValue(ref Key key, uint value);
        void GetUnsignedIntegerValue(); void SetSignedIntegerValue(); void GetSignedIntegerValue();
        [PreserveSig] int SetUnsignedLargeIntegerValue(ref Key key, ulong value);
        [PreserveSig] int GetUnsignedLargeIntegerValue(ref Key key, out ulong value);
        void SetSignedLargeIntegerValue(); void GetSignedLargeIntegerValue(); void SetFloatValue(); void GetFloatValue(); void SetErrorValue(); void GetErrorValue(); void SetKeyValue(); void GetKeyValue();
        [PreserveSig] int SetBoolValue(ref Key key, int value);
        [PreserveSig] int GetBoolValue(ref Key key, out int value);
        void SetIUnknownValue(); void GetIUnknownValue();
        [PreserveSig] int SetGuidValue(ref Key key, ref Guid value);
        [PreserveSig] int GetGuidValue(ref Key key, out Guid value);
    }
}

// The contents of a file of a device, read once from its beginning. Size -1 = not known. One that ends early is an error: half a picture must not pass for the whole.
internal sealed class DeviceStream(IStream from, long size) : Stream
{
    private long _done; private bool _closed;

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (count == 0) return 0;
        var at = offset == 0 ? buffer : new byte[count]; var got = Marshal.AllocCoTaskMem(4);
        int n;
        try { Marshal.WriteInt32(got, 0); from.Read(at, count, got); n = Marshal.ReadInt32(got); }
        catch (Exception ex) { throw new OnlineException("The device stopped sending the file: " + ex.Message); }
        finally { Marshal.FreeCoTaskMem(got); }
        if (at != buffer) Array.Copy(at, 0, buffer, offset, n);
        _done += n;
        if (n == 0 && _done < size) throw new OnlineException("The device sent only a part of the file");
        return n;
    }

    public override long Length => Math.Max(0, size);
    public override long Position { get => _done; set => throw new NotSupportedException(); }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (!_closed && disposing && Marshal.IsComObject(from)) Marshal.ReleaseComObject(from); _closed = true; base.Dispose(disposing); }
}

// Windows' message that such a device came or went. Unlike for a drive a window has to ask for it. Tests: tests/DevicesTests.cs.
internal static class DeviceNotice
{
    private static readonly Guid Portable = new("6ac27878-a6fa-4155-ba85-f98f491d4f33");      // GUID_DEVINTERFACE_WPD

    // Cards and sticks with a drive letter are portable devices for Windows too: Twin has them as drives.
    public static bool IsDevice(string id) => id.Length > 0 && !id.Contains("wpdbusenum", StringComparison.OrdinalIgnoreCase);

    public static void Ask(IntPtr window)
    {
        var what = new Filter { Size = Marshal.SizeOf<Filter>(), Type = 5 /* DBT_DEVTYP_DEVICEINTERFACE */, Class = Portable };
        RegisterDeviceNotification(window, ref what, 0);      // (ends with the window)
    }

    public static (bool Came, string Id)? Read(Message m)
    {
        if (m.Msg != MediaCard.Changed || (int)m.WParam is not (0x8000 or 0x8004) || m.LParam == 0) return null;
        if (Marshal.ReadInt32(m.LParam, 4) != 5 || Marshal.PtrToStructure<Guid>(m.LParam + 12) != Portable) return null;
        var id = Marshal.PtrToStringUni(m.LParam + 28) ?? "";
        return IsDevice(id) ? ((int)m.WParam == 0x8000, id) : null;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Filter { public int Size, Type, Reserved; public Guid Class; public int Name; }
    [DllImport("user32.dll", EntryPoint = "RegisterDeviceNotificationW")] private static extern IntPtr RegisterDeviceNotification(IntPtr window, ref Filter what, uint flags);
}
