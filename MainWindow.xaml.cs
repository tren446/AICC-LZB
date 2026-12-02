using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace AiccLzb;

public partial class MainWindow : Window
{
    private readonly LzbTcpClient _client = new();
    private readonly CabControlsClient _cabControls = new();
    private readonly AiccViewModel _viewModel = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        _client.StatusChanged += status => Dispatcher.Invoke(() => _viewModel.ConnectionStatus = status);
        _client.ParameterReceived += (name, value) => Dispatcher.Invoke(() => _viewModel.Apply(name, value));
        _cabControls.MotorCurrentReceived += amps => Dispatcher.Invoke(() =>
            _viewModel.Apply("motor_current", amps.ToString("0.##", CultureInfo.InvariantCulture)));
        Loaded += (_, _) =>
        {
            _ = _client.StartAsync();
            _ = _cabControls.StartAsync();
        };
        Closed += (_, _) =>
        {
            _ = _client.StopAsync();
            _ = _cabControls.StopAsync();
        };
    }
}

internal sealed class LzbTcpClient
{
    private static readonly string[] Subscriptions =
    [
        "speed",
        "lzb::supervising",
        "lzb::vziel",
        "lzb::vsoll",
        "lzb::zielentfernung",
        "asfa::akt::lzb",
        "stm::10::isolated"
    ];

    private readonly CancellationTokenSource _stop = new();
    private TcpClient? _client;

    public event Action<string>? StatusChanged;
    public event Action<string, string>? ParameterReceived;

    public async Task StartAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = new TcpClient();
                _client = client;
                await client.ConnectAsync(IPAddress.Loopback, 5090, _stop.Token);

                using (client)
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8))
                using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)) { AutoFlush = true })
                {
                    StatusChanged?.Invoke("Conectado a Server.exe · 127.0.0.1:5090");
                    foreach (var name in Subscriptions)
                        await writer.WriteLineAsync($"register({name})");

                    while (!_stop.IsCancellationRequested)
                    {
                        var line = await reader.ReadLineAsync(_stop.Token);
                        if (line is null) break;
                        var equals = line.IndexOf('=');
                        if (equals <= 0) continue;

                        var name = line[..equals].Trim();
                        var value = line[(equals + 1)..].Trim();
                        ParameterReceived?.Invoke(name, value);
                    }
                }
            }

            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                StatusChanged?.Invoke($"Esperando Server.exe en 127.0.0.1:5090 · {ex.Message}");
            }
            finally
            {
                _client?.Close();
                _client = null;
                if (!_stop.IsCancellationRequested)
                    StatusChanged?.Invoke("Conexión cerrada · reintentando Server.exe");
            }

            if (!_stop.IsCancellationRequested)
                await Task.Delay(TimeSpan.FromSeconds(1), _stop.Token);
        }
    }

    public async Task StopAsync()
    {
        _stop.Cancel();
        _client?.Close();
        await Task.CompletedTask;
    }
}

internal sealed class CabControlsClient
{
    private static readonly Uri Endpoint = new("http://127.0.0.1:2150/API/CABCONTROLS");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly CancellationTokenSource _stop = new();

    public event Action<float>? MotorCurrentReceived;

    public async Task StartAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var response = await Http.GetAsync(Endpoint, _stop.Token);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(_stop.Token);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: _stop.Token);
                if (TryGetAmmeter(document.RootElement, out var amps))
                    MotorCurrentReceived?.Invoke(amps);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (OperationCanceledException) { }
            catch (HttpRequestException) { }
            catch (JsonException) { }

            if (_stop.IsCancellationRequested) break;
            try { await Task.Delay(TimeSpan.FromMilliseconds(200), _stop.Token); }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { break; }
        }
    }

    public Task StopAsync()
    {
        _stop.Cancel();
        return Task.CompletedTask;
    }

    private static bool TryGetAmmeter(JsonElement root, out float amps)
    {
        amps = 0f;
        if (root.ValueKind != JsonValueKind.Array) return false;

        foreach (var control in root.EnumerateArray())
        {
            if (control.ValueKind != JsonValueKind.Object ||
                !control.TryGetProperty("TypeName", out var typeName) ||
                !string.Equals(typeName.GetString(), "AMMETER_ABS", StringComparison.OrdinalIgnoreCase) ||
                !control.TryGetProperty("MinValue", out var minValue) ||
                !control.TryGetProperty("MaxValue", out var maxValue) ||
                !control.TryGetProperty("RangeFraction", out var rangeFraction) ||
                !minValue.TryGetSingle(out var minimum) ||
                !maxValue.TryGetSingle(out var maximum) ||
                !rangeFraction.TryGetSingle(out var fraction))
                continue;

            amps = Math.Clamp(minimum + Math.Clamp(fraction, 0f, 1f) * (maximum - minimum), minimum, maximum);
            return true;
        }

        return false;
    }
}

internal sealed class AiccViewModel : INotifyPropertyChanged
{
    private static readonly (float DistanceM, float Segments)[] DistanceGraduations =
    [
        (0f, 0f), (50f, 3f), (150f, 6f), (250f, 9f),
        (500f, 12f), (750f, 15f), (1000f, 18f), (1500f, 23f), (2000f, 28f)
    ];
    private static readonly (float Value, double Angle)[] DialGraduations =
    [
        (0f, 238d), (20f, 278d), (40f, 318d), (60f, 360d),
        (80f, 402d), (100f, 442d), (120f, 482d)
    ];
    private string _connectionStatus = "Conectando a Server.exe…";
    private string _actualSpeed = "—";
    private string _targetSpeed = "—";
    private string _permittedSpeed = "—";
    private string _targetDistance = "—";
    private string _supervisionState = "SIN DATOS LZB";
    private string _asfaLzbState = "—";
    private string _lastUpdate = "Esperando datos";
    private bool _supervising;
    private bool _transmissionActive;
    private bool _isolated;
    private float? _speedKph;
    private float? _permittedSpeedKph = 0f;
    private float? _targetSpeedKph;
    private float? _targetDistanceM;
    private float? _motorCurrentA;

    public event PropertyChangedEventHandler? PropertyChanged;
    public string ConnectionEndpoint => "127.0.0.1:5090";
    public string ConnectionStatus { get => _connectionStatus; set => Set(ref _connectionStatus, value); }
    public string ActualSpeed { get => _actualSpeed; private set => Set(ref _actualSpeed, value); }
    public string TargetSpeed { get => _targetSpeed; private set => Set(ref _targetSpeed, value); }
    public string PermittedSpeed { get => _permittedSpeed; private set => Set(ref _permittedSpeed, value); }
    public string TargetDistance { get => _targetDistance; private set => Set(ref _targetDistance, value); }
    public string SupervisionState { get => _supervisionState; private set => Set(ref _supervisionState, value); }
    public string AsfaLzbState { get => _asfaLzbState; private set => Set(ref _asfaLzbState, value); }
    public string LastUpdate { get => _lastUpdate; private set => Set(ref _lastUpdate, value); }

    public double SpeedNeedleAngle => DialAngle(_speedKph, 120f);
    public double PermittedSpeedMarkerAngle => DialAngle(_permittedSpeedKph, 120f);
    public bool IsPermittedSpeedAvailable => true;
    public double MotorNeedleAngle => DialAngle(_motorCurrentA, 500f);
    public double DistanceBarFill => DistanceBarFraction(_targetDistanceM);
    public string PermittedSpeedDigits => Digits(_permittedSpeedKph, 3);
    public string TargetSpeedDigits => Digits(_targetSpeedKph, 3);
    public bool IsTransmissionActive => _transmissionActive;
    public string TargetDistanceDigits => _targetDistanceM.HasValue && _targetDistanceM.Value >= 2000f
        ? $"{Math.Clamp((int)(_targetDistanceM.Value / 1000f), 0, 99):00}00"
        : string.Empty;

    public Brush ConnectionBrush => ConnectionStatus.StartsWith("Conectado a Server.exe", StringComparison.Ordinal)
        ? Brushes.LawnGreen : Brushes.DarkOrange;
    public Brush SupervisionBrush => _supervising ? Brushes.LawnGreen : Brushes.DarkOrange;
    public Brush TransmissionBackground => _transmissionActive ? new SolidColorBrush(Color.FromRgb(32, 54, 35)) : new SolidColorBrush(Color.FromRgb(48, 40, 27));
    public Brush TransmissionForeground => _transmissionActive ? Brushes.LawnGreen : Brushes.DarkOrange;
    public Brush SupervisionBackground => _supervising ? new SolidColorBrush(Color.FromRgb(32, 54, 35)) : new SolidColorBrush(Color.FromRgb(42, 48, 50));
    public Brush SupervisionForeground => _supervising ? Brushes.LawnGreen : Brushes.Gray;
    public Brush IsolationBackground => _isolated ? new SolidColorBrush(Color.FromRgb(62, 35, 29)) : new SolidColorBrush(Color.FromRgb(32, 54, 35));
    public Brush IsolationForeground => _isolated ? Brushes.OrangeRed : Brushes.LawnGreen;

    public void Apply(string name, string value)
    {
        switch (name.ToLowerInvariant())
        {
            case "speed":
                _speedKph = ParseNumber(value);
                ActualSpeed = DisplayNumber(value);
                NotifyInstrumentReadouts();
                break;
            case "lzb::vziel":
                _targetSpeedKph = ParseNumber(value);
                TargetSpeed = DisplayNumber(value);
                NotifyInstrumentReadouts();
                break;
            case "lzb::vsoll":
                _permittedSpeedKph = ParseNumber(value) ?? 0f;
                PermittedSpeed = _permittedSpeedKph.Value.ToString("0", CultureInfo.InvariantCulture);
                NotifyInstrumentReadouts();
                break;
            case "lzb::zielentfernung":
                _targetDistanceM = ParseNumber(value);
                TargetDistance = DisplayNumber(value);
                NotifyInstrumentReadouts();
                break;
            case "motor_current":
                _motorCurrentA = ParseNumber(value);
                NotifyInstrumentReadouts();
                break;
            case "lzb::supervising":
                _supervising = value == "1";
                SupervisionState = value switch
                {
                    "1" => "SUPERVISIÓN LZB ACTIVA",
                    "-1" => "SUPERVISIÓN DELEGADA A ASFA",
                    _ => "LZB EN ESPERA"
                };
                OnPropertyChanged(nameof(SupervisionBrush));
                OnPropertyChanged(nameof(SupervisionBackground));
                OnPropertyChanged(nameof(SupervisionForeground));
                NotifyInstrumentReadouts();
                break;
            case "asfa::akt::lzb":
                _transmissionActive = value == "1";
                AsfaLzbState = _transmissionActive ? "LZB" : "ASFA";
                OnPropertyChanged(nameof(IsTransmissionActive));
                OnPropertyChanged(nameof(TransmissionBackground));
                OnPropertyChanged(nameof(TransmissionForeground));
                break;
            case "stm::10::isolated":
                _isolated = value == "1";
                OnPropertyChanged(nameof(IsolationBackground));
                OnPropertyChanged(nameof(IsolationForeground));
                break;
            default: return;
        }
        LastUpdate = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private static string DisplayNumber(string value) => string.IsNullOrWhiteSpace(value)
        ? "—"
        : float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number.ToString("0", CultureInfo.InvariantCulture)
            : value;

    private static float? ParseNumber(string value) => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
        ? number
        : null;

    private static double DialAngle(float? value, float maximum)
    {
        var dialValue = Math.Clamp((value ?? 0f) / maximum, 0f, 1f) * 120f;
        for (var index = 1; index < DialGraduations.Length; index++)
        {
            var upper = DialGraduations[index];
            if (dialValue > upper.Value) continue;
            var lower = DialGraduations[index - 1];
            var fraction = (dialValue - lower.Value) / (upper.Value - lower.Value);
            return lower.Angle + fraction * (upper.Angle - lower.Angle);
        }
        return DialGraduations[^1].Angle;
    }

    private static double DistanceBarFraction(float? distanceM)
    {
        if (!distanceM.HasValue || distanceM.Value <= 0f) return 0d;
        if (distanceM.Value >= 2000f) return 1d;
        for (var index = 1; index < DistanceGraduations.Length; index++)
        {
            var upper = DistanceGraduations[index];
            if (distanceM.Value > upper.DistanceM) continue;
            var lower = DistanceGraduations[index - 1];
            var fraction = (distanceM.Value - lower.DistanceM) / (upper.DistanceM - lower.DistanceM);
            var segments = lower.Segments + fraction * (upper.Segments - lower.Segments);
            return segments / 28d;
        }
        return 1d;
    }

    private static string Digits(float? value, int width) => value.HasValue
        ? Math.Clamp((int)Math.Round(value.Value), 0, 999).ToString(new string('0', width), CultureInfo.InvariantCulture)
        : "---";

    private void NotifyInstrumentReadouts()
    {
        OnPropertyChanged(nameof(SpeedNeedleAngle));
        OnPropertyChanged(nameof(PermittedSpeedMarkerAngle));
        OnPropertyChanged(nameof(IsPermittedSpeedAvailable));
        OnPropertyChanged(nameof(MotorNeedleAngle));
        OnPropertyChanged(nameof(DistanceBarFill));
        OnPropertyChanged(nameof(PermittedSpeedDigits));
        OnPropertyChanged(nameof(TargetSpeedDigits));
        OnPropertyChanged(nameof(TargetDistanceDigits));
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnPropertyChanged(name);
        if (name == nameof(ConnectionStatus)) OnPropertyChanged(nameof(ConnectionBrush));
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
