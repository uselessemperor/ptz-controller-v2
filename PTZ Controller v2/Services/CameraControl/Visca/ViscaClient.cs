using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace PTZ_Controller_v2.Services.CameraControl.Visca;

public sealed class ViscaClient : IAsyncDisposable
{
    private readonly string _cameraIp;
    private readonly int _port;

    private TcpClient? _tcpClient;
    private NetworkStream? _stream;

    public bool IsConnected => _tcpClient?.Connected == true && _stream != null;

    public ViscaClient(string cameraIp, int port = 5678)
    {
        _cameraIp = cameraIp;
        _port = port;
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (IsConnected)
            return;

        _tcpClient = new TcpClient();

        await _tcpClient.ConnectAsync(_cameraIp, _port, cancellationToken);

        _stream = _tcpClient.GetStream();
    }

    public async Task SendCommandAsync(
        byte[] command,
        CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
            await ConnectAsync(cancellationToken);

        if (_stream == null)
            throw new InvalidOperationException("VISCA stream is not available.");

        await _stream.WriteAsync(command, cancellationToken);
        await _stream.FlushAsync(cancellationToken);
    }

    public async Task SendConfirmedCommandAsync(byte[] command, CancellationToken cancellationToken)
    {
        await SendCommandAsync(command, cancellationToken);
        var stream = _stream ?? throw new InvalidOperationException("VISCA stream is not available.");
        var value = new byte[1];
        var response = new byte[16];
        byte? socket = null;

        while (true)
        {
            var length = 0;
            do
            {
                await stream.ReadExactlyAsync(value, cancellationToken);
                if (length == response.Length)
                    throw new IOException("The camera sent an invalid VISCA reply.");

                response[length++] = value[0];
            }
            while (value[0] != 0xFF);

            if (length < 3 || (response[0] & 0xF0) != 0x90)
                throw new IOException("The camera sent an invalid VISCA reply.");

            var replySocket = (byte)(response[1] & 0x0F);
            switch (response[1] & 0xF0)
            {
                case 0x40:
                    socket = replySocket;
                    break;
                case 0x50 when socket == null || socket == replySocket:
                    return;
                case 0x60 when socket == null || replySocket == 0 || socket == replySocket:
                    throw new IOException($"Camera rejected the command (VISCA error 0x{response[2]:X2}).");
            }
        }
    }

    public Task DisconnectAsync()
    {
        _stream?.Dispose();
        _stream = null;

        _tcpClient?.Dispose();
        _tcpClient = null;

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
    }
}