// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.InteropServices;
using CouchSubs.Translation;

namespace CouchSubs.App.Services;

/// <summary>Choose a DirectML index in IDXGIFactory1 enumeration order.</summary>
internal static unsafe class DxgiSpeakerAdapter
{
    private const int EnumAdapters1Slot = 12;
    private const int GetDesc1Slot = 10;
    private const uint SoftwareAdapter = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterDescription
    {
        public fixed char Name[128];
        public uint VendorId, DeviceId, SubsystemId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(in Guid iid, out nint factory);

    internal static (int Index, string? Name) Preferred()
    {
        var configured = Environment.GetEnvironmentVariable(OptionalGpuSessionFactory.DeviceIdVariable);
        if (!string.IsNullOrWhiteSpace(configured))
            return (OptionalGpuSessionFactory.ParseDeviceId(configured), null);

        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        if (CreateDXGIFactory1(in iid, out var factory) < 0 || factory == 0) return (0, null);
        try
        {
            var enumerate = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(nint**)factory)[EnumAdapters1Slot];
            var best = (Index: 0, Name: (string?)null);
            nuint dedicatedMemory = 0;
            for (uint index = 0; index <= OptionalGpuSessionFactory.MaxDeviceId; index++)
            {
                nint adapter;
                if (enumerate(factory, index, &adapter) < 0 || adapter == 0) break;
                try
                {
                    var describe = (delegate* unmanaged[Stdcall]<nint, AdapterDescription*, int>)(*(nint**)adapter)[GetDesc1Slot];
                    AdapterDescription description;
                    if (describe(adapter, &description) < 0 || (description.Flags & SoftwareAdapter) != 0) continue;
                    if (best.Name is not null && description.DedicatedVideoMemory <= dedicatedMemory) continue;
                    best = ((int)index, new string(description.Name, 0, 128).TrimEnd('\0'));
                    dedicatedMemory = description.DedicatedVideoMemory;
                }
                finally { Marshal.Release(adapter); }
            }
            return best;
        }
        finally { Marshal.Release(factory); }
    }
}
