using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PcMonitor.Core.Diagnostics;

internal static class RustDiagnosticLogBridge
{
    private const string LibraryName = "pcmonitor_core";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };
    private static int _nativeUnavailable;

    internal static bool TryInitialize(
        string logPath,
        string fatalPath,
        string sessionPath,
        string fatalMarkerPath,
        string sessionId,
        string sessionMarker,
        long nowUnixMilliseconds,
        out RustDiagnosticLogResponse? response) => TryCall(new
        {
            operation = "initialize",
            logPath,
            fatalPath,
            sessionPath,
            fatalMarkerPath,
            sessionId,
            sessionMarker,
            nowMillis = nowUnixMilliseconds,
        }, out response);

    internal static bool TryAppend(string line, long nowUnixMilliseconds, out int removedEntries)
    {
        removedEntries = 0;
        if (!TryCall(new
        {
            operation = "append",
            line,
            nowMillis = nowUnixMilliseconds,
        }, out RustDiagnosticLogResponse? response))
        {
            return false;
        }

        removedEntries = response!.RemovedEntries;
        return true;
    }

    internal static bool TryFlush(bool durable, long nowUnixMilliseconds) => TryCall(new
    {
        operation = "flush",
        durable,
        nowMillis = nowUnixMilliseconds,
    }, out _);

    internal static bool TryWriteFatalSnapshot(string header, long nowUnixMilliseconds) => TryCall(new
    {
        operation = "fatal_snapshot",
        header,
        nowMillis = nowUnixMilliseconds,
    }, out _);

    internal static bool TryEndSession(string? line, long nowUnixMilliseconds) => TryCall(new
    {
        operation = "end_session",
        line,
        nowMillis = nowUnixMilliseconds,
    }, out _);

    internal static bool TryClose(long nowUnixMilliseconds) => TryCall(new
    {
        operation = "close",
        nowMillis = nowUnixMilliseconds,
    }, out _);

    private static bool TryCall<TRequest>(TRequest request, out RustDiagnosticLogResponse? response)
    {
        response = null;
        if (Volatile.Read(ref _nativeUnavailable) != 0) return false;

        IntPtr nativeResponse = IntPtr.Zero;
        try
        {
            string requestJson = JsonSerializer.Serialize(request, JsonOptions);
            nativeResponse = CommandNative(requestJson);
            if (nativeResponse == IntPtr.Zero) return false;

            string? responseJson = Marshal.PtrToStringUTF8(nativeResponse);
            if (responseJson is null) return false;
            response = JsonSerializer.Deserialize<RustDiagnosticLogResponse>(responseJson, JsonOptions);
            if (response?.Ok == true) return true;

            Trace.TraceError("Rust diagnostic log operation failed: {0}", response?.Error ?? "empty native response");
            return false;
        }
        catch (Exception exception) when (
            exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or JsonException)
        {
            if (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
                Volatile.Write(ref _nativeUnavailable, 1);
            Trace.TraceError("Rust diagnostic log bridge is unavailable: {0}", exception);
            return false;
        }
        finally
        {
            if (nativeResponse != IntPtr.Zero)
            {
                try
                {
                    FreeNativeString(nativeResponse);
                }
                catch (Exception exception) when (
                    exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
                {
                    Volatile.Write(ref _nativeUnavailable, 1);
                    Trace.TraceError("Could not free the Rust diagnostic log response: {0}", exception);
                }
            }
        }
    }

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_log_v1_command")]
    private static extern IntPtr CommandNative([MarshalAs(UnmanagedType.LPUTF8Str)] string requestJson);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_log_v1_free_string")]
    private static extern void FreeNativeString(IntPtr value);
}

internal sealed class RustDiagnosticLogResponse
{
    public bool Ok { get; set; }
    public int RemovedEntries { get; set; }
    public int PreviousSession { get; set; }
    public string? Error { get; set; }
}
