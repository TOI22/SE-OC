using NATS.Client;
using SEOC.Plugin.Configuration;
using SEOC.Plugin.Infrastructure;
using System;

namespace SEOC.Plugin.Nats
{
    public class NatsConnectionManager : IDisposable
    {
        private IConnection _connection;
        private readonly PluginConfig _config;

        public NatsConnectionManager(PluginConfig config)
        {
            _config = config;
        }

        public IConnection Connection => _connection ?? throw new InvalidOperationException("NATS not connected");

        public void Connect()
        {
            try
            {
                var opts = ConnectionFactory.GetDefaultOptions();
                opts.Url = _config.NatsUrl;
                opts.Timeout = 5000; // 5s connection timeout
                if (!string.IsNullOrEmpty(_config.NatsUser))
                {
                    opts.User = _config.NatsUser;
                    opts.Password = _config.NatsPassword;
                }
                opts.MaxReconnect = -1;
                opts.ReconnectWait = 2000;
                opts.DisconnectedEventHandler = OnDisconnected;
                opts.ReconnectedEventHandler = OnReconnected;
                opts.AsyncErrorEventHandler = OnError;

                PluginLogger.Info($"NATS connecting to {opts.Url}...");
                _connection = new ConnectionFactory().CreateConnection(opts);
                PluginLogger.Info($"NATS connected to {opts.Url}. State: {_connection.State}");
            }
            catch (Exception ex)
            {
                PluginLogger.Error($"NATS connection to {_config.NatsUrl} FAILED", ex);
                throw;
            }
        }

        private void OnDisconnected(object sender, ConnEventArgs args)
        {
            PluginLogger.Warn($"NATS disconnected. State: {args.Conn?.State}");
        }

        private void OnReconnected(object sender, ConnEventArgs args)
        {
            PluginLogger.Info($"NATS reconnected. State: {args.Conn?.State}");
        }

        private void OnError(object sender, ErrEventArgs args)
        {
            PluginLogger.Error($"NATS async error: {args.Error}");
        }

        public void Dispose()
        {
            try
            {
                PluginLogger.Info("NATS disposing connection...");
                _connection?.Dispose();
                PluginLogger.Info("NATS connection disposed");
            }
            catch (Exception ex)
            {
                PluginLogger.Error("Error disposing NATS connection", ex);
            }
        }
    }
}
