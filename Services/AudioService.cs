using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Isla.Services;

/// <summary>An output device, e.g. Name "MSI MP251", Detail "NVIDIA High Definition Audio".</summary>
public sealed record AudioOutput(string Id, string Name, string Detail);

/// <summary>One app's volume in the mixer (all of an app's audio streams grouped together).</summary>
public sealed class AppVolume
{
    internal readonly List<SimpleAudioVolume> Streams = new();
    public string Name { get; internal set; } = "";
    public int ProcessId { get; internal set; }

    public float Volume
    {
        get { try { return Streams.Count > 0 ? Streams[0].Volume : 0; } catch { return 0; } }
        set { foreach (var s in Streams) try { s.Volume = Math.Clamp(value, 0, 1); } catch { } }
    }

    public bool Muted
    {
        get { try { return Streams.Count > 0 && Streams[0].Mute; } catch { return false; } }
        set { foreach (var s in Streams) try { s.Mute = value; } catch { } }
    }
}

/// <summary>Speaker volume and mute, plus per-app volumes, through Windows' Core Audio.</summary>
public sealed class AudioService : IMMNotificationClient
{
    private readonly Dispatcher _dispatcher;
    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDevice? _device;

    /// <summary>Master volume or mute changed (from anywhere: keys, Windows, Isla). Raised on the UI thread.</summary>
    public event Action? Changed;
    /// <summary>An output was plugged in/out, enabled/disabled, or the default output changed. UI thread.</summary>
    public event Action? DevicesChanged;

    public bool Available => _device != null;

    /// <summary>Id of the output Windows plays through now.</summary>
    public string? DefaultOutputId { get { try { return _device?.ID; } catch { return null; } } }

    /// <summary>Active outputs: "Speakers (Realtek Audio)" → Name "Speakers", Detail "Realtek Audio".</summary>
    public List<AudioOutput> GetOutputs()
    {
        var list = new List<AudioOutput>();
        try
        {
            foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                string full = d.FriendlyName ?? "";
                string name = full, detail = "";
                int paren = full.IndexOf(" (", StringComparison.Ordinal);
                if (paren > 0 && full.EndsWith(')'))
                {
                    name = full[..paren];
                    detail = full[(paren + 2)..^1];
                }
                list.Add(new AudioOutput(d.ID, name, detail));
            }
        }
        catch { }
        return list.OrderBy(o => o.Name).ToList();
    }

    /// <summary>Makes this output the default for everything (music, games, calls).</summary>
    public bool SetDefaultOutput(string id)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            bool ok = true;
            foreach (int role in new[] { 0 /* console */, 1 /* multimedia */, 2 /* communications */ })
                ok &= policy.SetDefaultEndpoint(id, role) == 0;
            Marshal.ReleaseComObject(policy);
            return ok;
        }
        catch { return false; }
    }

    // Windows' internal (undocumented, but stable since Windows 7) interface for changing the default device;
    // the same one the Sound control panel and tools like EarTrumpet use. Only the slot order matters here.
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
        [PreserveSig] int SetEndpointVisibility();
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    public AudioService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public void Start()
    {
        try { _enumerator.RegisterEndpointNotificationCallback(this); } catch { }
        Attach();
    }

    private void Attach()
    {
        if (_device != null)
        {
            try { _device.AudioEndpointVolume.OnVolumeNotification -= OnVolume; } catch { }
        }

        try
        {
            _device = _enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
                ? _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
                : null;
            if (_device != null) _device.AudioEndpointVolume.OnVolumeNotification += OnVolume;
        }
        catch { _device = null; }
    }

    private void OnVolume(AudioVolumeNotificationData data) =>
        _dispatcher.InvokeAsync(() => Changed?.Invoke());

    public float Volume
    {
        get { try { return _device?.AudioEndpointVolume.MasterVolumeLevelScalar ?? 0; } catch { return 0; } }
        set { try { if (_device != null) _device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(value, 0, 1); } catch { } }
    }

    public bool Muted
    {
        get { try { return _device?.AudioEndpointVolume.Mute ?? false; } catch { return false; } }
        set { try { if (_device != null) _device.AudioEndpointVolume.Mute = value; } catch { } }
    }

    /// <summary>Apps currently holding an audio stream on the speakers, loudest first by name.</summary>
    public List<AppVolume> GetApps()
    {
        var apps = new Dictionary<string, AppVolume>(StringComparer.OrdinalIgnoreCase);
        if (_device == null) return new();
        try
        {
            var manager = _device.AudioSessionManager;
            manager.RefreshSessions();
            var sessions = manager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                var s = sessions[i];
                if (s.IsSystemSoundsSession || s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired)
                    continue;
                int pid = (int)s.GetProcessID;
                string name = AppName(pid, s.DisplayName);
                if (string.IsNullOrEmpty(name)) continue;

                if (!apps.TryGetValue(name, out var app))
                    apps[name] = app = new AppVolume { Name = name, ProcessId = pid };
                app.Streams.Add(s.SimpleAudioVolume);
            }
        }
        catch { }
        return apps.Values.OrderBy(a => a.Name).ToList();
    }

    private static string AppName(int pid, string displayName)
    {
        if (pid == 0) return "";
        try
        {
            using var p = Process.GetProcessById(pid);
            try
            {
                var description = p.MainModule?.FileVersionInfo.FileDescription;
                if (!string.IsNullOrWhiteSpace(description)) return Tidy(description);
            }
            catch { /* protected process: fall back to its name */ }
            return Tidy(p.ProcessName);
        }
        catch
        {
            return displayName.StartsWith('@') ? "" : displayName;
        }
    }

    private static string Tidy(string name)
    {
        name = name.Trim();
        if (name.Length > 0) name = char.ToUpper(name[0]) + name[1..];
        return name;
    }

    // ---- IMMNotificationClient: follow the default speakers when they change ----

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia)
            _dispatcher.InvokeAsync(() => { Attach(); Changed?.Invoke(); DevicesChanged?.Invoke(); });
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => RaiseDevicesChanged();
    public void OnDeviceAdded(string pwstrDeviceId) => RaiseDevicesChanged();
    public void OnDeviceRemoved(string deviceId) => RaiseDevicesChanged();

    private void RaiseDevicesChanged() => _dispatcher.InvokeAsync(() => DevicesChanged?.Invoke());
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
}
