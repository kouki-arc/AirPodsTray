using System.Runtime.InteropServices;

namespace AirPodsTray;

/// <summary>
/// 在預設輸出裝置上維持一條無聲的音訊串流，讓藍牙音訊通道不要休眠。
/// 直接使用 WASAPI，只送「靜音」旗標，不解碼任何音檔。需在 UI 執行緒使用。
/// </summary>
internal sealed class SilentStream : ISilentStream
{
    private const long BufferDuration = 2 * 10_000_000; // 2 秒，單位 100 ns
    private const uint SilentFlag = 2;                  // AUDCLNT_BUFFERFLAGS_SILENT

    private readonly System.Windows.Forms.Timer _refill = new() { Interval = 500 };
    private readonly Func<string, bool> _matchesOutput;
    private IAudioClient? _client;
    private IAudioRenderClient? _render;
    private uint _bufferFrames;

    public SilentStream(Func<string, bool> matchesOutput)
    {
        _matchesOutput = matchesOutput;
        _refill.Tick += (_, _) => Refill();
    }

    public bool Running => _client != null;

    public void Start()
    {
        if (Running) return;
        object? enumerator = null, device = null;
        var format = IntPtr.Zero;
        try
        {
            enumerator = new MMDeviceEnumerator();
            ((IMMDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(0, 1, out var endpoint);
            device = endpoint;
            // WinRT 查詢和 WASAPI 取裝置之間可能發生切換，要確認即將啟用的 endpoint 本身。
            if (!_matchesOutput(ReadName(endpoint))) return;

            var clientId = typeof(IAudioClient).GUID;
            endpoint.Activate(ref clientId, 23, IntPtr.Zero, out var client);
            _client = (IAudioClient)client;
            _client.GetMixFormat(out format);
            _client.Initialize(0, 0, BufferDuration, 0, format, IntPtr.Zero);
            _client.GetBufferSize(out _bufferFrames);

            var renderId = typeof(IAudioRenderClient).GUID;
            _client.GetService(ref renderId, out var render);
            _render = (IAudioRenderClient)render;
            Fill();
            _client.Start();
            _refill.Start();
        }
        catch (COMException)
        {
            // 裝置剛好中斷；由呼叫端下一次檢查時再試。
            Stop();
        }
        finally
        {
            if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
            Release(device);
            Release(enumerator);
        }
    }

    public void Stop()
    {
        _refill.Stop();
        try { _client?.Stop(); } catch (COMException) { /* 裝置已移除 */ }
        Release(_render);
        Release(_client);
        _render = null;
        _client = null;
    }

    private void Refill()
    {
        try { Fill(); }
        catch (COMException) { Stop(); } // 耳機斷線或輸出裝置改變
    }

    private void Fill()
    {
        if (_client == null || _render == null) return;
        _client.GetCurrentPadding(out var queued);
        var free = _bufferFrames - queued;
        if (free == 0) return;
        _render.GetBuffer(free, out _);
        _render.ReleaseBuffer(free, SilentFlag);
    }

    private static string ReadName(IMMDevice endpoint)
    {
        endpoint.OpenPropertyStore(0, out var store); // STGM_READ
        var name = new PropertyKey { Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };
        var value = default(PropVariant);
        try
        {
            store.GetValue(ref name, out value); // PKEY_Device_FriendlyName，VT_LPWSTR
            return value.Type == 31 ? Marshal.PtrToStringUni(value.Text) ?? "" : "";
        }
        finally
        {
            PropVariantClear(ref value);
            Release(store);
        }
    }

    private static void Release(object? com)
    {
        if (com != null) Marshal.FinalReleaseComObject(com);
    }

    public void Dispose()
    {
        Stop();
        _refill.Dispose();
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int stateMask, out IntPtr devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        void OpenPropertyStore(uint access, out IPropertyStore store);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey { public Guid Format; public uint Id; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Text;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, uint flags, long bufferDuration, long period, IntPtr format, IntPtr session);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint frames);
        void IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long normal, out long minimum);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr handle);
        void GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        void GetBuffer(uint frames, out IntPtr data);
        void ReleaseBuffer(uint frames, uint flags);
    }
}
