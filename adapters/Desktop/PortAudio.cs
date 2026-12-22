using System.Runtime.InteropServices;

namespace VoiceEngine.Desktop;

internal static unsafe class Pa
{
    const string Lib="voiceengine-portaudio";
    static Pa() => NativeLibrary.SetDllImportResolver(typeof(Pa).Assembly,(name,assembly,path)=>{
        if(name!=Lib)return IntPtr.Zero;
        var custom=Environment.GetEnvironmentVariable("VOICEENGINE_PORTAUDIO");
        if(!string.IsNullOrWhiteSpace(custom)&&NativeLibrary.TryLoad(custom,out var h))return h;
        foreach(var candidate in OperatingSystem.IsWindows()?new[]{"portaudio.dll","libportaudio-2.dll"}:OperatingSystem.IsLinux()?new[]{"libportaudio.so.2","libportaudio.so"}:new[]{"libportaudio.2.dylib","libportaudio.dylib"})
            if(NativeLibrary.TryLoad(candidate,assembly,path,out var lib))return lib;
        throw new DllNotFoundException("PortAudio not found: Linux libportaudio2 / Windows x64 portaudio.dll");
    });
    [StructLayout(LayoutKind.Sequential)] internal struct DeviceInfo {public int Version;public IntPtr Name;public int HostApi,MaxInput,MaxOutput;public double LowInput,LowOutput,HighInput,HighOutput,DefaultRate;}
    [StructLayout(LayoutKind.Sequential)] internal struct HostInfo {public int Version,Type;public IntPtr Name;public int DeviceCount,DefaultInput,DefaultOutput;}
    [StructLayout(LayoutKind.Sequential)] internal struct Parameters {public int Device,Channels;public CULong Format;public double Latency;public IntPtr HostInfo;}
    [StructLayout(LayoutKind.Sequential)] internal struct TimeInfo {public double Adc,Current,Dac;}
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int Callback(float* input,float* output,CULong frames,TimeInfo* time,CULong flags,IntPtr user);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern int Pa_Initialize();
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern int Pa_Terminate();
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern int Pa_GetDeviceCount();
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern int Pa_GetDefaultInputDevice();
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern int Pa_GetDefaultOutputDevice();
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr Pa_GetDeviceInfo(int device);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr Pa_GetHostApiInfo(int host);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern int Pa_IsFormatSupported(ref Parameters input,ref Parameters output,double rate);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern int Pa_OpenStream(out IntPtr stream,ref Parameters input,ref Parameters output,double rate,CULong frames,CULong flags,Callback callback,IntPtr user);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern int Pa_StartStream(IntPtr stream);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern int Pa_AbortStream(IntPtr stream);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern int Pa_CloseStream(IntPtr stream);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern int Pa_IsStreamActive(IntPtr stream);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr Pa_GetErrorText(int error);
    internal static string Error(int error)=>Marshal.PtrToStringUTF8(Pa_GetErrorText(error))??$"PortAudio error {error}";
    internal static void Check(int error){if(error<0)throw new IOException(Error(error));}
    internal static DeviceInfo Info(int index){var p=Pa_GetDeviceInfo(index);if(p==IntPtr.Zero)throw new IOException("Audio device unavailable");return Marshal.PtrToStructure<DeviceInfo>(p);}
    internal static string Host(int index){var p=Pa_GetHostApiInfo(index);return p==IntPtr.Zero?"?":Marshal.PtrToStringUTF8(Marshal.PtrToStructure<HostInfo>(p).Name)??"?";}
}
public sealed record DesktopDevice(int Index,string Name,string Host,int InputChannels,int OutputChannels,bool DefaultInput,bool DefaultOutput)
{
    public override string ToString()=>$"{Name} [{Host}] ({Index})";
}
