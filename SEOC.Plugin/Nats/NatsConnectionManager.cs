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
            var opts = ConnectionFactory.GetDefaultOptions();
            opts.Url = _config.NatsUrl;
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

            _connection = new ConnectionFactory().CreateConnection(opts);
            PluginLogger.Info($"NATS connected to {opts.Url}");
        }

        private void OnDisconnected(object sender, ConnEventArgs args)
        {
            PluginLogger.Warn("NATS disconnected. Outbound queue accumulating...");
        }

        private void OnReconnected(object sender, ConnEventArgs args)
        {
            PluginLogger.Info("NATS reconnected.");
        }

        private void OnError(object sender, ErrEventArgs args)
        {
            PluginLogger.Error($"NATS error: {args.Error}");
        }

        public void Dispose()
        {
            _connection?.Dispose();
        }
    }
}
