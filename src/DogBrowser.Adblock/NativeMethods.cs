using System.Runtime.InteropServices;

namespace DogBrowser.Adblock;

/// <summary>P/Invoke surface of native/dogblock (a C ABI over Brave's adblock-rust).</summary>
internal static partial class NativeMethods
{
    private const string Lib = "dogblock";

    public const int Allow = 0;
    public const int Block = 1;
    public const int Redirect = 2;
    public const int Error = -1;

    [LibraryImport(Lib, EntryPoint = "dog_engine_new", StringMarshalling = StringMarshalling.Utf8)]
    public static partial EngineHandle EngineNew(string rules, string? trustedRules);

    [LibraryImport(Lib, EntryPoint = "dog_engine_deserialize")]
    public static unsafe partial EngineHandle EngineDeserialize(byte* data, nuint len);

    [LibraryImport(Lib, EntryPoint = "dog_engine_serialize")]
    public static partial IntPtr EngineSerialize(EngineHandle engine, out nuint len);

    [LibraryImport(Lib, EntryPoint = "dog_buffer_free")]
    public static partial void BufferFree(IntPtr data, nuint len);

    [LibraryImport(Lib, EntryPoint = "dog_engine_free")]
    public static partial void EngineFree(IntPtr engine);

    [LibraryImport(Lib, EntryPoint = "dog_string_free")]
    public static partial void StringFree(IntPtr s);

    [LibraryImport(Lib, EntryPoint = "dog_engine_use_resources_json", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool EngineUseResourcesJson(EngineHandle engine, string json);

    [LibraryImport(Lib, EntryPoint = "dog_engine_check", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int EngineCheck(EngineHandle engine, string url, string sourceUrl, string requestType, out IntPtr redirect);

    [LibraryImport(Lib, EntryPoint = "dog_engine_url_cosmetic_resources", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr EngineUrlCosmeticResources(EngineHandle engine, string url);

    [LibraryImport(Lib, EntryPoint = "dog_engine_hidden_class_id_selectors", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr EngineHiddenClassIdSelectors(EngineHandle engine, string classesJson, string idsJson, string exceptionsJson);

    /// <summary>Copies a string returned by the library and frees the native copy.</summary>
    public static string? TakeString(IntPtr p)
    {
        if (p == IntPtr.Zero)
            return null;
        try { return Marshal.PtrToStringUTF8(p); }
        finally { StringFree(p); }
    }
}

/// <summary>
/// Owns a native engine. P/Invoke calls add a reference while they run, so disposing
/// an engine that another thread is still using is safe: it is freed after the call.
/// </summary>
internal sealed class EngineHandle() : SafeHandle(IntPtr.Zero, ownsHandle: true)
{
    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle()
    {
        NativeMethods.EngineFree(handle);
        return true;
    }
}
