namespace RTCMLogger
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;

    /// <summary>Broadcasts RTCM bytes to every TCP client (RTKNAVI: Input Stream "TCP Client") and optionally to a file.</summary>
    public sealed class RtcmStreamServer : IDisposable
    {
        readonly TcpListener _listener;
        readonly List<TcpClient> _clients = new List<TcpClient>();
        readonly object _lock = new object();
        readonly Thread _accept;
        FileStream _file;
        volatile bool _stop;

        public int Port { get; }
        public int ClientCount
        {
            get
            {
                lock (_lock)
                {
                    return _clients.Count;
                }
            }
        }

        public RtcmStreamServer(int port = 5000, string recordPath = null)
        {
            Port = port;
            _listener = new TcpListener(IPAddress.Any, port);
            _listener.Start();
            if (recordPath != null)
            {
                _file = new FileStream(recordPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            }

            _accept = new Thread(AcceptLoop) { IsBackground = true, Name = "rtcm-accept" };
            _accept.Start();
        }

        void AcceptLoop()
        {
            while (!_stop)
            {
                try
                {
                    var c = _listener.AcceptTcpClient();
                    c.NoDelay = true;
                    lock (_lock)
                    {
                        _clients.Add(c);
                    }
                }
                catch (SocketException)
                {
                    if (_stop)
                    {
                        return;
                    }
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
            }
        }

        public void Send(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return;
            }

            if (_file != null)
            {
                _file.Write(data, 0, data.Length);
                _file.Flush();
            }

            lock (_lock)
            {
                for (int i = _clients.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        _clients[i].GetStream().Write(data, 0, data.Length);
                    }
                    catch (Exception)
                    {
                        try
                        {
                            _clients[i].Close();
                        }
                        catch
                        {
                        }

                        _clients.RemoveAt(i);
                    }
                }
            }
        }

        public void Dispose()
        {
            _stop = true;
            try
            {
                _listener.Stop();
            }
            catch
            {
            }

            lock (_lock)
            {
                foreach (var c in _clients)
                {
                    try
                    {
                        c.Close();
                    }
                    catch
                    {
                    }
                }

                _clients.Clear();
            }

            _file?.Dispose(); _file = null;
        }
    }
}
