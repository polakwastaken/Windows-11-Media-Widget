using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace MediaWidget
{
    public sealed class AppAudio : IDisposable
    {
        private readonly List<ISimpleAudioVolume> _simple = new();
        private readonly List<IChannelAudioVolume> _channels = new();
        private static readonly Dictionary<string, float> MutedLevels = new();
        private static Guid _context = Guid.Empty;

        public bool Available => _simple.Count > 0 || _channels.Count > 0;
        public string ProcessName { get; private set; }
        public DateTime LastRefresh { get; private set; }

        public bool NeedsRefresh(string processName) =>
            !Available || ProcessName != processName || (DateTime.Now - LastRefresh).TotalSeconds > 5;

        public void Refresh(string processName)
        {
            Release();
            ProcessName = processName;
            LastRefresh = DateTime.Now;
            if (string.IsNullOrEmpty(processName)) return;
            object enumeratorObj = null;
            IMMDeviceCollection devices = null;
            try
            {
                var pids = new HashSet<uint>(Process.GetProcessesByName(processName).Select(p => { using (p) return (uint)p.Id; }));
                if (pids.Count == 0) return;

                enumeratorObj = new MMDeviceEnumeratorCom();
                var enumerator = (IMMDeviceEnumerator)enumeratorObj;
                if (enumerator.EnumAudioEndpoints(ERender, DeviceStateActive, out devices) != 0) return;
                devices.GetCount(out int deviceCount);

                for (int d = 0; d < deviceCount; d++)
                {
                    if (devices.Item(d, out IMMDevice device) != 0 || device == null) continue;
                    try { CollectSessions(device, pids); }
                    finally { Marshal.ReleaseComObject(device); }
                }
            }
            catch { }
            finally
            {
                if (devices != null) Marshal.ReleaseComObject(devices);
                if (enumeratorObj != null) Marshal.ReleaseComObject(enumeratorObj);
            }
        }

        private const int ERender = 0;
        private const int DeviceStateActive = 1;
        private const int ClsCtxAll = 23;

        private void CollectSessions(IMMDevice device, HashSet<uint> pids)
        {
            object managerObj = null;
            IAudioSessionEnumerator sessions = null;
            try
            {
                var iid = typeof(IAudioSessionManager2).GUID;
                if (device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out managerObj) != 0) return;
                var manager = (IAudioSessionManager2)managerObj;
                if (manager.GetSessionEnumerator(out sessions) != 0) return;

                sessions.GetCount(out int count);
                for (int i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out object sessionObj) != 0 || sessionObj == null) continue;
                    bool keep = false;
                    try
                    {
                        if (sessionObj is IAudioSessionControl2 ctl && ctl.GetProcessId(out uint pid) == 0 && pids.Contains(pid))
                        {
                            if (sessionObj is ISimpleAudioVolume simple)
                            {
                                RepairChannelVolume(sessionObj, simple);
                                _simple.Add(simple);
                                keep = true;
                            }
                            else if (sessionObj is IChannelAudioVolume ch) { _channels.Add(ch); keep = true; }
                        }
                    }
                    finally
                    {
                        if (!keep) Marshal.ReleaseComObject(sessionObj);
                    }
                }
            }
            finally
            {
                if (sessions != null) Marshal.ReleaseComObject(sessions);
                if (managerObj != null) Marshal.ReleaseComObject(managerObj);
            }
        }

        private static void RepairChannelVolume(object session, ISimpleAudioVolume simple)
        {
            if (session is not IChannelAudioVolume ch) return;
            try
            {
                if (ch.GetChannelCount(out uint n) != 0 || n == 0) return;
                float max = 0;
                for (uint c = 0; c < n; c++)
                    if (ch.GetChannelVolume(c, out float cv) == 0) max = Math.Max(max, cv);
                if (max >= 0.999f) return;

                simple.GetMasterVolume(out float master);
                var ones = Enumerable.Repeat(1f, (int)n).ToArray();
                ch.SetAllVolumes(n, ones, ref _context);
                if (max <= 0.001f) simple.SetMute(1, ref _context);
                else simple.SetMasterVolume(Math.Clamp(master * max, 0f, 1f), ref _context);
                App.Log($"Kanal-Lautstärke repariert: Kanal {max:0.00} → 1, App {master:0.00} → {master * max:0.00}");
            }
            catch { }
        }

        private float? RawVolume
        {
            get
            {
                try
                {
                    if (_simple.Count > 0 && _simple[0].GetMasterVolume(out float v) == 0) return v;
                    foreach (var ch in _channels)
                    {
                        if (ch.GetChannelCount(out uint n) != 0 || n == 0) continue;
                        float max = 0;
                        for (uint c = 0; c < n; c++)
                            if (ch.GetChannelVolume(c, out float cv) == 0) max = Math.Max(max, cv);
                        return max;
                    }
                }
                catch { }
                return null;
            }
            set
            {
                if (value == null) return;
                float v = Math.Clamp(value.Value, 0f, 1f);
                foreach (var s in _simple) { try { s.SetMasterVolume(v, ref _context); } catch { } }
                foreach (var ch in _channels)
                {
                    try
                    {
                        if (ch.GetChannelCount(out uint n) != 0 || n == 0) continue;
                        var levels = Enumerable.Repeat(v, (int)n).ToArray();
                        ch.SetAllVolumes(n, levels, ref _context);
                    }
                    catch { }
                }
            }
        }

        public float? Volume
        {
            get => Muted && ProcessName != null && MutedLevels.TryGetValue(ProcessName, out var saved) ? saved : RawVolume;
            set
            {
                if (value == null) return;
                if (ProcessName != null) MutedLevels.Remove(ProcessName);
                foreach (var s in _simple) { try { s.SetMute(0, ref _context); } catch { } }
                RawVolume = value;
            }
        }

        public bool Muted
        {
            get
            {
                try
                {
                    if (_simple.Count > 0) return _simple[0].GetMute(out int m) == 0 && m != 0;
                    return ProcessName != null && MutedLevels.ContainsKey(ProcessName);
                }
                catch { return false; }
            }
            set
            {
                if (_simple.Count > 0)
                {
                    foreach (var s in _simple) { try { s.SetMute(value ? 1 : 0, ref _context); } catch { } }
                    return;
                }
                if (ProcessName == null) return;
                if (value && !MutedLevels.ContainsKey(ProcessName))
                {
                    MutedLevels[ProcessName] = RawVolume ?? 1f;
                    RawVolume = 0;
                }
                else if (!value && MutedLevels.TryGetValue(ProcessName, out var saved))
                {
                    MutedLevels.Remove(ProcessName);
                    RawVolume = saved;
                }
            }
        }

        public void Release()
        {
            foreach (var v in _simple) { try { Marshal.ReleaseComObject(v); } catch { } }
            foreach (var v in _channels) { try { Marshal.ReleaseComObject(v); } catch { } }
            _simple.Clear();
            _channels.Clear();
        }

        public void Dispose() => Release();

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
        }

        [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName(out IntPtr name);
            [PreserveSig] int SetDisplayName(IntPtr value, IntPtr context);
            [PreserveSig] int GetIconPath(out IntPtr path);
            [PreserveSig] int SetIconPath(IntPtr value, IntPtr context);
            [PreserveSig] int GetGroupingParam(out Guid param);
            [PreserveSig] int SetGroupingParam(IntPtr param, IntPtr context);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr notifications);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notifications);
            [PreserveSig] int GetSessionIdentifier(out IntPtr id);
            [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
            [PreserveSig] int GetProcessId(out uint pid);
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float level, ref Guid context);
            [PreserveSig] int GetMasterVolume(out float level);
            [PreserveSig] int SetMute(int mute, ref Guid context);
            [PreserveSig] int GetMute(out int mute);
        }

        [ComImport, Guid("1C158861-B533-4B30-B1CF-E853E51C59B8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IChannelAudioVolume
        {
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetChannelVolume(uint index, float level, ref Guid context);
            [PreserveSig] int GetChannelVolume(uint index, out float level);
            [PreserveSig] int SetAllVolumes(uint count, [MarshalAs(UnmanagedType.LPArray)] float[] levels, ref Guid context);
            [PreserveSig] int GetAllVolumes(uint count, [MarshalAs(UnmanagedType.LPArray)] float[] levels);
        }
    }
}
