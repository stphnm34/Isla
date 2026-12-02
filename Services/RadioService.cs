using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Devices.Radios;

namespace Isla.Services;

/// <summary>Wi-Fi and Bluetooth on/off. A radio that isn't in this PC stays null, and its tile is hidden.</summary>
public sealed class RadioService
{
    private readonly Dispatcher _dispatcher;

    public Radio? WiFi { get; private set; }
    public Radio? Bluetooth { get; private set; }

    /// <summary>Radios found, or one switched on/off. UI thread.</summary>
    public event Action? Changed;

    public RadioService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public async Task StartAsync()
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return;
            var radios = await Radio.GetRadiosAsync();
            WiFi = radios.FirstOrDefault(r => r.Kind == RadioKind.WiFi);
            Bluetooth = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            foreach (var r in new[] { WiFi, Bluetooth })
                if (r != null) r.StateChanged += (_, _) => _dispatcher.InvokeAsync(() => Changed?.Invoke());
        }
        catch { }
        Changed?.Invoke();
    }

    public static bool IsOn(Radio? r)
    {
        try { return r?.State == RadioState.On; } catch { return false; }
    }

    public async Task ToggleAsync(Radio? radio)
    {
        if (radio == null) return;
        try { await radio.SetStateAsync(IsOn(radio) ? RadioState.Off : RadioState.On); } catch { }
        Changed?.Invoke();
    }
}
