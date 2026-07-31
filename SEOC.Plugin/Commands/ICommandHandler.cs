using NATS.Client;

namespace SEOC.Plugin.Commands
{
    /// <summary>
    /// Interface for NATS command handlers.
    /// </summary>
    public interface ICommandHandler
    {
        /// <summary>
        /// The NATS subject pattern this handler subscribes to.
        /// Supports wildcards: * (single token) and > (multi token).
        /// </summary>
        string SubjectPattern { get; }

        /// <summary>
        /// Deserializes the NATS message payload into a MainThreadCommand.
        /// </summary>
        /// <param name="natsMsg">The NATS message containing serialized data.</param>
        /// <returns>A MainThreadCommand to be queued for main thread execution.</returns>
        MainThreadCommand Deserialize(Msg natsMsg);
    }
}
