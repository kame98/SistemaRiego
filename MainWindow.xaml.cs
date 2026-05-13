using System.IO;
using System.IO.Ports;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MySqlConnector;

namespace SistemaRiegoClienteServidor;

public partial class MainWindow : Window
{
    private const string Password = "123";
    private const int UmbralSeco = 401;
    private const int UmbralHumedo = 400;
    private const int DistanciaMovimientoCm = 35;
    private const string WebServiceUrl = "http://localhost:44363/api/riego";

    private static readonly HttpClient WebServiceClient = new();

    private readonly List<TcpClient> _serverClients = [];
    private readonly object _clientsLock = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _serverCts;
    private TcpClient? _client;
    private CancellationTokenSource? _clientCts;
    private SerialPort? _arduinoPort;
    private CancellationTokenSource? _arduinoCts;
    private int? _lastHumidity;
    private int? _lastDistance;
    private bool _movementDetected;
    private string _lastIrrigationState = "";
    private string _loginPassword = "";
    private DateTime _systemStartedAt;
    private CancellationTokenSource? _webServiceCts;
    private readonly StringBuilder _irPasswordBuffer = new();
    private int _failedLoginAttempts;
    private int _lockMultiplier;
    private DateTime? _loginLockedUntil;
    private CancellationTokenSource? _loginLockCts;

    public MainWindow()
    {
        InitializeComponent();
        RefreshArduinoPorts();
    }

    private void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        TryLogin();
    }

    private void PasswordBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TryLogin();
        }
    }

    private void TryLogin()
    {
        if (IsLoginLocked())
        {
            UpdateLoginLockMessage();
            return;
        }

        if (PasswordBox.Password == Password)
        {
            _loginPassword = PasswordBox.Password;
            _systemStartedAt = DateTime.Now;
            _irPasswordBuffer.Clear();
            _failedLoginAttempts = 0;
            _lockMultiplier = 0;
            _loginLockedUntil = null;
            LoginMessageText.Foreground = BrushFromHex("#027A48");
            LoginMessageText.Text = "Sesion iniciado correctamente Bienvenido";
            UpdatePinCells("");
            PasswordBox.Clear();
            LoginPanel.Visibility = Visibility.Collapsed;
            SystemPanel.Visibility = Visibility.Visible;
            AddLog("Sistema iniciado correctamente.");
            StartWebServiceSender();
            return;
        }

        RegisterFailedLogin();
        PasswordBox.Focus();
    }

    private async void LogoutButton_Click(object sender, RoutedEventArgs e)
    {
        StopWebServiceSender();
        StopArduino();
        await StopClientAsync();
        await StopServerAsync();
        SystemPanel.Visibility = Visibility.Collapsed;
        LoginPanel.Visibility = Visibility.Visible;
        PasswordBox.Clear();
        _irPasswordBuffer.Clear();
        UpdatePinCells("");
        PasswordBox.Focus();
    }

    private void RegisterFailedLogin()
    {
        _failedLoginAttempts++;
        PasswordBox.Clear();
        _irPasswordBuffer.Clear();
        UpdatePinCells("");

        if (_failedLoginAttempts >= 3)
        {
            _failedLoginAttempts = 0;
            _lockMultiplier++;
            int lockSeconds = 30 * _lockMultiplier;
            _loginLockedUntil = DateTime.Now.AddSeconds(lockSeconds);
            LoginMessageText.Foreground = BrushFromHex("#B42318");
            StartLoginLockCountdown();
            return;
        }

        int remaining = 3 - _failedLoginAttempts;
        LoginMessageText.Foreground = BrushFromHex("#B42318");
        LoginMessageText.Text = $"Contraseña incorrecta intentelo de nuevo. Intentos restantes: {remaining}";
    }

    private bool IsLoginLocked()
    {
        return _loginLockedUntil is not null && DateTime.Now < _loginLockedUntil.Value;
    }

    private void StartLoginLockCountdown()
    {
        _loginLockCts?.Cancel();
        _loginLockCts = new CancellationTokenSource();
        _ = LoginLockCountdownAsync(_loginLockCts.Token);
    }

    private async Task LoginLockCountdownAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && IsLoginLocked())
        {
            await Dispatcher.InvokeAsync(UpdateLoginLockMessage);
            await Task.Delay(1000, token);
        }

        if (!token.IsCancellationRequested)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                LoginMessageText.Foreground = BrushFromHex("#5B6B63");
                LoginMessageText.Text = "Puede intentar ingresar nuevamente.";
            });
        }
    }

    private void UpdateLoginLockMessage()
    {
        int seconds = Math.Max(0, (int)Math.Ceiling((_loginLockedUntil!.Value - DateTime.Now).TotalSeconds));
        LoginMessageText.Foreground = BrushFromHex("#B42318");
        LoginMessageText.Text = $"Inicio de sesion bloqueado. Espere {seconds} segundos.";
    }

    private void UpdatePinCells(string pin)
    {
        PinCell1.Text = pin.Length >= 1 ? "*" : "";
        PinCell2.Text = pin.Length >= 2 ? "*" : "";
        PinCell3.Text = pin.Length >= 3 ? "*" : "";
    }

    private async void StartServerButton_Click(object sender, RoutedEventArgs e)
    {
        await TestMySqlConnectionAsync();
    }

    private void RefreshPortsButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshArduinoPorts();
    }

    private void RefreshArduinoPorts()
    {
        string? selectedPort = ArduinoPortComboBox.SelectedItem as string;
        string[] ports = SerialPort.GetPortNames().OrderBy(port => port).ToArray();

        ArduinoPortComboBox.ItemsSource = ports;
        LoginArduinoPortComboBox.ItemsSource = ports;

        if (ports.Contains(selectedPort))
        {
            ArduinoPortComboBox.SelectedItem = selectedPort;
            LoginArduinoPortComboBox.SelectedItem = selectedPort;
        }
        else if (ports.Contains("COM4"))
        {
            ArduinoPortComboBox.SelectedItem = "COM4";
            LoginArduinoPortComboBox.SelectedItem = "COM4";
        }
        else if (ports.Length > 0)
        {
            ArduinoPortComboBox.SelectedIndex = 0;
            LoginArduinoPortComboBox.SelectedIndex = 0;
        }

        ArduinoStatusText.Text = ports.Length == 0
            ? "No se detectaron puertos COM. Conecta el Arduino y presiona Puertos."
            : $"Puertos disponibles: {string.Join(", ", ports)}";
        LoginArduinoStatusText.Text = ports.Length == 0
            ? "No se detectaron puertos COM."
            : $"Puertos disponibles: {string.Join(", ", ports)}";
    }

    private void StartArduinoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_arduinoPort is not null)
        {
            StopArduino();
            return;
        }

        bool isLoginPanel = LoginPanel.Visibility == Visibility.Visible;
        string? portName = (isLoginPanel ? LoginArduinoPortComboBox.SelectedItem : ArduinoPortComboBox.SelectedItem) as string;

        if (string.IsNullOrWhiteSpace(portName))
        {
            MessageBox.Show("Selecciona el puerto COM del Arduino.", "Puerto requerido", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string baudRateText = isLoginPanel ? LoginBaudRateTextBox.Text.Trim() : BaudRateTextBox.Text.Trim();

        if (!int.TryParse(baudRateText, out int baudRate))
        {
            MessageBox.Show("La velocidad debe ser un numero. Para tu codigo usa 9600.", "Velocidad invalida", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            _arduinoPort = new SerialPort(portName, baudRate)
            {
                Encoding = Encoding.UTF8,
                NewLine = "\n",
                ReadTimeout = 100,
                DtrEnable = true,
                RtsEnable = true
            };

            _arduinoCts = new CancellationTokenSource();
            _arduinoPort.Open();
            _arduinoPort.DiscardInBuffer();

            StartArduinoButton.Content = "Desconectar";
            LoginStartArduinoButton.Content = "Desconectar";
            ArduinoStatusText.Text = $"Arduino conectado en {portName} a {baudRate} baudios";
            LoginArduinoStatusText.Text = $"Control IR conectado en {portName}";
            AddLog($"Arduino conectado en {portName}.");
            _ = Task.Run(() => ReadArduinoLoopAsync(_arduinoCts.Token));
        }
        catch (Exception ex)
        {
            AddLog($"No se pudo conectar Arduino: {ex.Message}");
            MessageBox.Show(ex.Message, "Error conectando Arduino", MessageBoxButton.OK, MessageBoxImage.Error);
            StopArduino();
        }
    }

    private async Task ReadArduinoLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            SerialPort? serialPort = _arduinoPort;

            if (serialPort is null || !serialPort.IsOpen)
            {
                break;
            }

            try
            {
                string line = CleanSerialText(serialPort.ReadLine());

                if (!string.IsNullOrWhiteSpace(line))
                {
                    await HandleArduinoLineAsync(line);
                }
            }
            catch (TimeoutException)
            {
                await Task.Delay(10, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException ex)
            {
                await Dispatcher.InvokeAsync(() => AddLog($"Error leyendo Arduino: {ex.Message}"));
                break;
            }
            catch (InvalidOperationException)
            {
                break;
            }
        }
    }

    private async Task HandleArduinoLineAsync(string line)
    {
        await Dispatcher.InvokeAsync(() =>
        {
            AddLog($"Arduino envio: {line}");
            ProcessSensorMessage(line);
        });

        if (_listener is not null)
        {
            await BroadcastAsync(line, _serverCts?.Token ?? CancellationToken.None, processLocally: false);
        }
    }

    private static string CleanSerialText(string text)
    {
        return text
            .Trim()
            .Replace("->", "->")
            .Replace("h??medo", "humedo", StringComparison.OrdinalIgnoreCase)
            .Replace("h?medo", "humedo", StringComparison.OrdinalIgnoreCase)
            .Replace("hÃºmedo", "humedo", StringComparison.OrdinalIgnoreCase)
            .Replace("hÃƒÂºmedo", "humedo", StringComparison.OrdinalIgnoreCase)
            .Replace("???", "->")
            .Replace("??", "->");
    }

    private void StopArduino()
    {
        if (_arduinoPort is null)
        {
            return;
        }

        try
        {
            _arduinoCts?.Cancel();
            _arduinoPort.Close();
            _arduinoPort.Dispose();
            _arduinoCts?.Dispose();
        }
        catch
        {
        }
        finally
        {
            _arduinoPort = null;
            _arduinoCts = null;
            StartArduinoButton.Content = "Conectar";
            LoginStartArduinoButton.Content = "Conectar";
            ArduinoStatusText.Text = "Arduino desconectado";
            LoginArduinoStatusText.Text = "Control IR desconectado";
            AddLog("Arduino desconectado.");
        }
    }

    private async Task AcceptClientsAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && _listener is not null)
            {
                TcpClient tcpClient = await _listener.AcceptTcpClientAsync(token);

                lock (_clientsLock)
                {
                    _serverClients.Add(tcpClient);
                }

                Dispatcher.Invoke(() => AddLog("Cliente conectado al servidor."));
                _ = ReadServerClientAsync(tcpClient, token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            Dispatcher.Invoke(() => AddLog($"Error del servidor: {ex.Message}"));
        }
    }

    private async Task ReadServerClientAsync(TcpClient tcpClient, CancellationToken token)
    {
        try
        {
            using StreamReader reader = new(tcpClient.GetStream(), Encoding.UTF8);

            while (!token.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(token);

                if (line is null)
                {
                    break;
                }

                await BroadcastAsync(line, token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
        catch (Exception ex)
        {
            Dispatcher.Invoke(() => AddLog($"Error leyendo cliente: {ex.Message}"));
        }
        finally
        {
            RemoveServerClient(tcpClient);
        }
    }

    private async Task BroadcastAsync(string message, CancellationToken token, bool processLocally = true)
    {
        byte[] data = Encoding.UTF8.GetBytes(message.Trim() + Environment.NewLine);
        List<TcpClient> snapshot;

        lock (_clientsLock)
        {
            snapshot = [.. _serverClients];
        }

        foreach (TcpClient tcpClient in snapshot)
        {
            try
            {
                await tcpClient.GetStream().WriteAsync(data, token);
            }
            catch
            {
                RemoveServerClient(tcpClient);
            }
        }

        if (!processLocally)
        {
            return;
        }

        Dispatcher.Invoke(() =>
        {
            AddLog($"Servidor recibio: {message}");
            ProcessSensorMessage(message);
        });
    }

    private async Task StopServerAsync()
    {
        _serverCts?.Cancel();
        _listener?.Stop();
        _listener = null;

        List<TcpClient> snapshot;
        lock (_clientsLock)
        {
            snapshot = [.. _serverClients];
            _serverClients.Clear();
        }

        foreach (TcpClient tcpClient in snapshot)
        {
            tcpClient.Close();
        }

        _serverCts?.Dispose();
        _serverCts = null;

        await Dispatcher.InvokeAsync(() =>
        {
            StartServerButton.Content = "Iniciar";
            ServerStatusText.Text = "Servidor detenido";
            AddLog("Servidor detenido.");
        });
    }

    private async void ConnectClientButton_Click(object sender, RoutedEventArgs e)
    {
        await LoadDatabaseRecordsAsync();
    }

    private async Task ReadClientMessagesAsync(TcpClient tcpClient, CancellationToken token)
    {
        try
        {
            using StreamReader reader = new(tcpClient.GetStream(), Encoding.UTF8);

            while (!token.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(token);

                if (line is null)
                {
                    break;
                }

                Dispatcher.Invoke(() =>
                {
                    AddLog($"Cliente recibio: {line}");
                    ProcessSensorMessage(line);
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
        catch (Exception ex)
        {
            Dispatcher.Invoke(() => AddLog($"Error del cliente: {ex.Message}"));
        }
        finally
        {
            await StopClientAsync();
        }
    }

    private async Task StopClientAsync()
    {
        _clientCts?.Cancel();
        _client?.Close();
        _client = null;
        _clientCts?.Dispose();
        _clientCts = null;

        await Dispatcher.InvokeAsync(() =>
        {
            ConnectClientButton.Content = "Conectar";
            ClientStatusText.Text = "Cliente desconectado";
        });
    }

    private async void SendManualDataButton_Click(object sender, RoutedEventArgs e)
    {
        await Task.CompletedTask;
    }

    private async void SimulateDryButton_Click(object sender, RoutedEventArgs e)
    {
        await SendManualDataAsync("Humedad: 650");
    }

    private async void SimulateWetButton_Click(object sender, RoutedEventArgs e)
    {
        await SendManualDataAsync("Humedad: 430");
    }

    private async void SimulateNearObjectButton_Click(object sender, RoutedEventArgs e)
    {
        await SendManualDataAsync("Distancia: 30 cm");
    }

    private async void SimulateClearDistanceButton_Click(object sender, RoutedEventArgs e)
    {
        await SendManualDataAsync("Distancia: 50 cm");
    }

    private async Task SendManualDataAsync(string message)
    {
        if (_listener is null)
        {
            MessageBox.Show("Primero inicia el servidor.", "Servidor detenido", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        await BroadcastAsync(message, _serverCts?.Token ?? CancellationToken.None);
    }

    private string GetMySqlConnectionString()
    {
        string serverIp = ServerPortTextBox.Text.Trim();

        return $"Server={serverIp};Port=3306;Database=sistema_riego;User ID=kevin;Password=1234;SslMode=None;Protocol=Tcp;AllowPublicKeyRetrieval=True;";
    }

    private async Task TestMySqlConnectionAsync()
    {
        try
        {
            await using MySqlConnection connection = new(GetMySqlConnectionString());
            await connection.OpenAsync();

            ServerStatusText.Text = $"Servidor MySQL conectado: {ServerPortTextBox.Text.Trim()}:3306";
            ClientStatusText.Text = "Conexion MySQL activa";
            AddLog("Conexion MySQL correcta.");
            await LoadDatabaseRecordsAsync();
        }
        catch (Exception ex)
        {
            ServerStatusText.Text = "No se pudo conectar a MySQL";
            AddLog($"Error MySQL: {ex.Message}");
            MessageBox.Show(ex.Message, "Error de MySQL", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task LoadDatabaseRecordsAsync()
    {
        try
        {
            List<RiegoDbRecord> records = [];

            await using MySqlConnection connection = new(GetMySqlConnectionString());
            await connection.OpenAsync();

            await using MySqlCommand command = connection.CreateCommand();
            command.CommandText = """
                SELECT id, contraseña, inicio, Motivo, Humedad, Distancia, Creado
                FROM riego_registros
                ORDER BY id DESC;
                """;

            await using MySqlDataReader reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                records.Add(new RiegoDbRecord
                {
                    Id = reader.GetInt32("id"),
                    Contrasena = reader.GetString("contraseña"),
                    Inicio = reader.GetDateTime("inicio"),
                    Motivo = reader.GetString("Motivo"),
                    Humedad = reader.IsDBNull(reader.GetOrdinal("Humedad")) ? null : reader.GetInt32("Humedad"),
                    Distancia = reader.IsDBNull(reader.GetOrdinal("Distancia")) ? null : reader.GetInt32("Distancia"),
                    Creado = reader.GetDateTime("Creado")
                });
            }

            DatabaseDataGrid.ItemsSource = records;
            ClientStatusText.Text = $"Registros cargados: {records.Count}";
        }
        catch (Exception ex)
        {
            ClientStatusText.Text = "No se pudo cargar la tabla";
            AddLog($"Error cargando MySQL: {ex.Message}");
        }
    }

    private async void CreateRecordButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteRecordCommandAsync(isUpdate: false);
    }

    private async void UpdateRecordButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteRecordCommandAsync(isUpdate: true);
    }

    private async Task ExecuteRecordCommandAsync(bool isUpdate)
    {
        try
        {
            RiegoDbRecord record = ReadRecordForm();

            await using MySqlConnection connection = new(GetMySqlConnectionString());
            await connection.OpenAsync();

            await using MySqlCommand command = connection.CreateCommand();

            if (isUpdate)
            {
                if (record.Id <= 0)
                {
                    MessageBox.Show("Selecciona un registro para actualizar.", "Registro requerido", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                command.CommandText = """
                    UPDATE riego_registros
                    SET contraseña = @contrasena,
                        inicio = @inicio,
                        Motivo = @motivo,
                        Humedad = @humedad,
                        Distancia = @distancia
                    WHERE id = @id;
                    """;
                command.Parameters.AddWithValue("@id", record.Id);
            }
            else
            {
                command.CommandText = """
                    INSERT INTO riego_registros (contraseña, inicio, Motivo, Humedad, Distancia)
                    VALUES (@contrasena, @inicio, @motivo, @humedad, @distancia);
                    """;
            }

            AddRecordParameters(command, record);
            await command.ExecuteNonQueryAsync();
            AddLog(isUpdate ? "Registro actualizado en MySQL." : "Registro creado en MySQL.");
            ClearRecordForm();
            await LoadDatabaseRecordsAsync();
        }
        catch (Exception ex)
        {
            AddLog($"Error guardando registro: {ex.Message}");
            MessageBox.Show(ex.Message, "Error CRUD MySQL", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void DeleteRecordButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(DbIdTextBox.Text, out int id) || id <= 0)
        {
            MessageBox.Show("Selecciona un registro para eliminar.", "Registro requerido", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            await using MySqlConnection connection = new(GetMySqlConnectionString());
            await connection.OpenAsync();

            await using MySqlCommand command = connection.CreateCommand();
            command.CommandText = "DELETE FROM riego_registros WHERE id = @id;";
            command.Parameters.AddWithValue("@id", id);
            await command.ExecuteNonQueryAsync();

            AddLog("Registro eliminado de MySQL.");
            ClearRecordForm();
            await LoadDatabaseRecordsAsync();
        }
        catch (Exception ex)
        {
            AddLog($"Error eliminando registro: {ex.Message}");
            MessageBox.Show(ex.Message, "Error CRUD MySQL", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ClearRecordFormButton_Click(object sender, RoutedEventArgs e)
    {
        ClearRecordForm();
    }

    private void DatabaseDataGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (DatabaseDataGrid.SelectedItem is not RiegoDbRecord record)
        {
            return;
        }

        DbIdTextBox.Text = record.Id.ToString();
        DbPasswordTextBox.Text = record.Contrasena;
        DbInicioTextBox.Text = record.Inicio.ToString("yyyy-MM-dd HH:mm:ss");
        DbMotivoComboBox.Text = record.Motivo;
        DbHumedadTextBox.Text = record.Humedad?.ToString() ?? "";
        DbDistanciaTextBox.Text = record.Distancia?.ToString() ?? "";
    }

    private RiegoDbRecord ReadRecordForm()
    {
        return new RiegoDbRecord
        {
            Id = int.TryParse(DbIdTextBox.Text, out int id) ? id : 0,
            Contrasena = string.IsNullOrWhiteSpace(DbPasswordTextBox.Text) ? "123" : DbPasswordTextBox.Text.Trim(),
            Inicio = DateTime.TryParse(DbInicioTextBox.Text, out DateTime inicio) ? inicio : DateTime.Now,
            Motivo = DbMotivoComboBox.Text,
            Humedad = int.TryParse(DbHumedadTextBox.Text, out int humedad) ? humedad : null,
            Distancia = int.TryParse(DbDistanciaTextBox.Text, out int distancia) ? distancia : null
        };
    }

    private void ClearRecordForm()
    {
        DbIdTextBox.Text = "";
        DbPasswordTextBox.Text = "123";
        DbInicioTextBox.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        DbMotivoComboBox.SelectedIndex = 0;
        DbHumedadTextBox.Text = "";
        DbDistanciaTextBox.Text = "";
        DatabaseDataGrid.SelectedItem = null;
    }

    private static void AddRecordParameters(MySqlCommand command, RiegoDbRecord record)
    {
        command.Parameters.AddWithValue("@contrasena", record.Contrasena);
        command.Parameters.AddWithValue("@inicio", record.Inicio);
        command.Parameters.AddWithValue("@motivo", record.Motivo);
        command.Parameters.AddWithValue("@humedad", record.Humedad.HasValue ? record.Humedad.Value : DBNull.Value);
        command.Parameters.AddWithValue("@distancia", record.Distancia.HasValue ? record.Distancia.Value : DBNull.Value);
    }

    private void ProcessSensorMessage(string message)
    {
        if (LoginPanel.Visibility == Visibility.Visible && TryProcessIrLoginMessage(message))
        {
            return;
        }

        if (message.StartsWith("DIGITO:", StringComparison.OrdinalIgnoreCase))
        {
            string claveParcial = message.Substring(7).Trim();
            UpdatePinCells(claveParcial);
            return;
        }

        if (message.StartsWith("LOGIN:", StringComparison.OrdinalIgnoreCase))
        {
            string clave = message.Substring(6).Trim();

            if (clave == Password)
            {
                _loginPassword = clave;
                _systemStartedAt = DateTime.Now;
                LoginMessageText.Text = "";
                LoginPanel.Visibility = Visibility.Collapsed;
                SystemPanel.Visibility = Visibility.Visible;
                AddLog("Login correcto desde control remoto.");
                StartWebServiceSender();
            }
            else
            {
                AddLog("Login incorrecto desde control remoto.");
                RegisterFailedLogin();
            }
            return;
        }



        bool processedDistance = ProcessDistanceMessage(message);
        bool processedHumidity = ProcessHumidityMessage(message, allowPlainNumber: !processedDistance);

        if (!processedDistance && !processedHumidity && LooksLikeMovementStopMessage(message))
        {
            _movementDetected = true;
            UpdateMovementStatus();
            UpdateIrrigationStatus();
        }
    }

    private bool TryProcessIrLoginMessage(string message)
    {
        string value = message.Trim();

        if (IsLoginLocked())
        {
            UpdateLoginLockMessage();
            return true;
        }

        if (value.StartsWith("DIGITO:", StringComparison.OrdinalIgnoreCase))
        {
            value = value[7..].Trim();
            _irPasswordBuffer.Clear();
            _irPasswordBuffer.Append(value);
            PasswordBox.Password = value;
            UpdatePinCells(value);
            return true;
        }
        else if (value.StartsWith("IR:", StringComparison.OrdinalIgnoreCase))
        {
            value = value[3..].Trim();
        }

        if (value.Equals("BORRAR", StringComparison.OrdinalIgnoreCase)
            || value.Equals("CLEAR", StringComparison.OrdinalIgnoreCase)
            || value == "*")
        {
            _irPasswordBuffer.Clear();
            PasswordBox.Clear();
            UpdatePinCells("");
            return true;
        }

        if (value.StartsWith("LOGIN:", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("CLAVE:", StringComparison.OrdinalIgnoreCase))
        {
            string password = value[(value.IndexOf(':') + 1)..].Trim();

            if (password.Equals("INCORRECTO", StringComparison.OrdinalIgnoreCase))
            {
                AddLog("Login incorrecto desde control remoto.");
                RegisterFailedLogin();
                return true;
            }

            PasswordBox.Password = password;
            UpdatePinCells(password);
            TryLogin();
            return true;
        }

        Match digitMatch = Regex.Match(value, @"\d");

        if (!digitMatch.Success)
        {
            return false;
        }

        _irPasswordBuffer.Append(digitMatch.Value);
        PasswordBox.Password = _irPasswordBuffer.ToString();
        UpdatePinCells(_irPasswordBuffer.ToString());

        return true;
    }



    private bool ProcessHumidityMessage(string message, bool allowPlainNumber)
    {
        bool looksLikeHumidity = message.Contains("humedad", StringComparison.OrdinalIgnoreCase)
            || message.Contains("suelo", StringComparison.OrdinalIgnoreCase)
            || allowPlainNumber;

        if (!looksLikeHumidity)
        {
            return false;
        }

        int? humidity = ExtractHumidityValue(message, allowPlainNumber);

        if (humidity is null)
        {
            return false;
        }

        _lastHumidity = humidity.Value;
        HumidityValueText.Text = humidity.Value.ToString();
        UpdateIrrigationStatus();
        return true;
    }

    private bool ProcessDistanceMessage(string message)
    {
        int? distance = ExtractDistanceValue(message);

        if (distance is null)
        {
            return false;
        }

        _lastDistance = distance.Value;
        _movementDetected = distance.Value <= DistanciaMovimientoCm;
        DistanceValueText.Text = distance.Value.ToString();

        UpdateMovementStatus();
        UpdateIrrigationStatus();
        return true;
    }

    private void UpdateMovementStatus()
    {
        if (_movementDetected)
        {
            MovementTitleText.Text = "MOVIMIENTO DETECTADO";
            MovementBodyText.Text = $"Objeto a {_lastDistance} cm. Riego activo por movimiento.";
            MovementAlertBorder.Background = BrushFromHex("#FEEFC3");
            MovementAlertBorder.BorderBrush = BrushFromHex("#B54708");
            MovementTitleText.Foreground = BrushFromHex("#B54708");
            AddLog("ALERTA: Movimiento a 35 cm o menos. Riego activo.");
            return;
        }

        MovementTitleText.Text = "Sin deteccion para riego";
        MovementBodyText.Text = _lastDistance is null
            ? "Esperando lectura del sensor ultrasonico."
            : $"Distancia: {_lastDistance} cm. El sensor no esta activando el riego.";
        MovementAlertBorder.Background = BrushFromHex("#E9EFEA");
        MovementAlertBorder.BorderBrush = BrushFromHex("#CBD8CE");
        MovementTitleText.Foreground = BrushFromHex("#173C2E");
    }

    private void UpdateIrrigationStatus()
    {
        if (_movementDetected)
        {
            ShowIrrigationAlert(
                "REGANDO",
                "Movimiento detectado a 35 cm o menos. La bomba se activa por el sensor ultrasonico.",
                "#FEEFC3",
                "#B54708",
                "regando_movimiento");
            return;
        }

        if (_lastHumidity is null)
        {
            return;
        }

        if (_lastHumidity.Value >= UmbralSeco)
        {
            ShowIrrigationAlert(
                "REGANDO",
                "Suelo seco. La bomba esta activa y el LED verde debe estar encendido.",
                "#FEEFC3",
                "#B54708",
                "regando");
        }
        else if (_lastHumidity.Value <= UmbralHumedo)
        {
            ShowIrrigationAlert(
                "RIEGO DETENIDO",
                "Suelo humedo. La bomba esta apagada y el LED rojo debe estar encendido.",
                "#D1FADF",
                "#027A48",
                "detenido");
        }
    }

    private static int? ExtractHumidityValue(string message, bool allowPlainNumber)
    {
        Match humidityMatch = Regex.Match(
            message,
            @"(?:humedad|suelo)\D*(-?\d+)",
            RegexOptions.IgnoreCase);

        if (humidityMatch.Success && int.TryParse(humidityMatch.Groups[1].Value, out int labeledHumidity))
        {
            return labeledHumidity;
        }

        return allowPlainNumber ? ExtractFirstNumber(message) : null;
    }

    private static int? ExtractDistanceValue(string message)
    {
        Match labeledDistanceMatch = Regex.Match(
            message,
            @"(?:distancia|ultrason\w*)\D*(-?\d+)",
            RegexOptions.IgnoreCase);

        if (labeledDistanceMatch.Success && int.TryParse(labeledDistanceMatch.Groups[1].Value, out int labeledDistance))
        {
            return labeledDistance;
        }

        Match centimetersMatch = Regex.Match(
            message,
            @"(-?\d+)\s*cm\b",
            RegexOptions.IgnoreCase);

        if (centimetersMatch.Success && int.TryParse(centimetersMatch.Groups[1].Value, out int centimetersDistance))
        {
            return centimetersDistance;
        }

        return null;
    }

    private static int? ExtractFirstNumber(string message)
    {
        Match match = Regex.Match(message, @"-?\d+");

        if (match.Success && int.TryParse(match.Value, out int value))
        {
            return value;
        }

        return null;
    }

    private static bool LooksLikeMovementStopMessage(string message)
    {
        return message.Contains("movimiento", StringComparison.OrdinalIgnoreCase)
            || message.Contains("objeto", StringComparison.OrdinalIgnoreCase)
            || message.Contains("persona", StringComparison.OrdinalIgnoreCase)
            || message.Contains("detecto", StringComparison.OrdinalIgnoreCase)
            || message.Contains("detectado", StringComparison.OrdinalIgnoreCase);
    }

    private void StartWebServiceSender()
    {
        StopWebServiceSender();
        _webServiceCts = new CancellationTokenSource();
        _ = SendToWebServiceLoopAsync(_webServiceCts.Token);
    }

    private void StopWebServiceSender()
    {
        _webServiceCts?.Cancel();
        _webServiceCts?.Dispose();
        _webServiceCts = null;
    }

    private async Task SendToWebServiceLoopAsync(CancellationToken token)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(5));

        while (!token.IsCancellationRequested && await timer.WaitForNextTickAsync(token))
        {
            try
            {
                Dictionary<string, object?> request = await Dispatcher.InvokeAsync(CreateWebServicePayload);
                HttpResponseMessage response = await WebServiceClient.PostAsJsonAsync(WebServiceUrl, request, token);

                if (response.IsSuccessStatusCode)
                {
                    await Dispatcher.InvokeAsync(() => AddLog("Registro enviado al Web Service."));
                }
                else
                {
                    await Dispatcher.InvokeAsync(() => AddLog($"Web Service respondió: {(int)response.StatusCode}"));
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                await Dispatcher.InvokeAsync(() => AddLog($"No se pudo registrar en Web Service: {ex.Message}"));
            }
        }
    }

    private RiegoRegistroRequest CreateWebServiceRequest()
    {
        return new RiegoRegistroRequest
        {
            contraseña = _loginPassword,
            inicio = _systemStartedAt,
            Motivo = GetIrrigationStartedBy(),
            Humedad = _lastHumidity,
            Distancia = _lastDistance,
            Creado = DateTime.Now
        };
    }

    private Dictionary<string, object?> CreateWebServicePayload()
    {
        return new Dictionary<string, object?>
        {
            ["contraseña"] = _loginPassword,
            ["inicio"] = _systemStartedAt,
            ["motivo"] = GetIrrigationStartedBy(),
            ["humedad"] = _lastHumidity,
            ["distancia"] = _lastDistance,
            ["creado"] = DateTime.Now
        };
    }

    private string GetIrrigationStartedBy()
    {
        if (_movementDetected)
        {
            return "deteccion_movimiento";
        }

        if (_lastHumidity >= UmbralSeco)
        {
            return "tierra_seca";
        }

        return "detenido";
    }

    private sealed class RiegoRegistroRequest
    {
        public string contraseña { get; set; } = "";
        public DateTime inicio { get; set; }
        public string Motivo { get; set; } = "";
        public int? Humedad { get; set; }
        public int? Distancia { get; set; }
        public DateTime Creado { get; set; }
    }

    private sealed class RiegoDbRecord
    {
        public int Id { get; set; }
        public string Contrasena { get; set; } = "";
        public DateTime Inicio { get; set; }
        public string Motivo { get; set; } = "";
        public int? Humedad { get; set; }
        public int? Distancia { get; set; }
        public DateTime Creado { get; set; }
    }

    private void ShowIrrigationAlert(string title, string body, string background, string foreground, string state)
    {
        AlertTitleText.Text = title;
        AlertBodyText.Text = body;
        AlertBorder.Background = BrushFromHex(background);
        AlertBorder.BorderBrush = BrushFromHex(foreground);
        AlertTitleText.Foreground = BrushFromHex(foreground);

        if (_lastIrrigationState != state)
        {
            _lastIrrigationState = state;
            AddLog($"ALERTA: {title}");
        }
    }

    private static SolidColorBrush BrushFromHex(string hex)
    {
        return (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    }

    private void RemoveServerClient(TcpClient tcpClient)
    {
        lock (_clientsLock)
        {
            _serverClients.Remove(tcpClient);
        }

        tcpClient.Close();
    }

    private void AddLog(string message)
    {
        LogListBox.Items.Insert(0, $"{DateTime.Now:HH:mm:ss} - {message}");

        while (LogListBox.Items.Count > 100)
        {
            LogListBox.Items.RemoveAt(LogListBox.Items.Count - 1);
        }
    }

    protected override async void OnClosed(EventArgs e)
    {
        StopWebServiceSender();
        StopArduino();
        await StopClientAsync();
        await StopServerAsync();
        base.OnClosed(e);
    }
}
