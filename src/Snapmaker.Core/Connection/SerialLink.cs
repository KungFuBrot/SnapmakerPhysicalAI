using System.IO.Ports;

namespace Snapmaker.Core.Connection;

/// <summary>Zeilenweiser Zugriff auf eine serielle Leitung. Tests setzen eine nachgebaute Gegenstelle ein.</summary>
public interface ISerialLink : IDisposable
{
    void DiscardInput();

    void WriteLine(string line);

    /// <summary>Nächste Zeile; wirft <see cref="TimeoutException"/>, wenn in der Zeit keine kommt.</summary>
    string ReadLine(TimeSpan timeout);
}

/// <summary>USB-Anschluss des Snapmaker-Controllers: serielle Schnittstelle mit 115200 Baud.</summary>
public sealed class SerialPortLink : ISerialLink
{
    private readonly SerialPort _port;

    public SerialPortLink(string portName)
    {
        _port = new SerialPort(portName, 115200) { NewLine = "\n", WriteTimeout = 3000 };
        _port.Open();
    }

    public static IReadOnlyList<string> PortNames() => SerialPort.GetPortNames().Distinct().Order().ToArray();

    public void DiscardInput() => _port.DiscardInBuffer();

    public void WriteLine(string line) => _port.WriteLine(line);

    public string ReadLine(TimeSpan timeout)
    {
        _port.ReadTimeout = (int)timeout.TotalMilliseconds;
        return _port.ReadLine();
    }

    public void Dispose() => _port.Dispose();
}
