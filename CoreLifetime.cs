using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// Windows closes the job handle when the client exits, including forced termination.
static class CoreLifetime {
    const uint KillOnJobClose=0x2000;
    const int ExtendedLimitInformation=9;
    [StructLayout(LayoutKind.Sequential)]
    struct Limits {
        public long ProcessTime,JobTime;
        public uint Flags;
        public UIntPtr MinWorkingSet,MaxWorkingSet;
        public uint ActiveProcesses;
        public UIntPtr Affinity;
        public uint Priority,Scheduling;
        public ulong ReadOps,WriteOps,OtherOps,ReadBytes,WriteBytes,OtherBytes;
        public UIntPtr ProcessMemory,JobMemory,PeakProcessMemory,PeakJobMemory;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetInformationJobObject(SafeFileHandle job,int kind,ref Limits limits,int size);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);

    static SafeFileHandle job;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]
    public static void Attach(Process child) {
        if(job==null) {
            var handle=CreateJobObject(IntPtr.Zero,null);
            var limits=new Limits {Flags=KillOnJobClose};
            if(handle.IsInvalid || !SetInformationJobObject(handle,ExtendedLimitInformation,ref limits,Marshal.SizeOf(limits))) {
                var error=new Win32Exception();
                handle.Dispose();
                throw error;
            }
            job=handle;
        }
        if(!AssignProcessToJobObject(job,child.Handle)) throw new Win32Exception();
    }
}
