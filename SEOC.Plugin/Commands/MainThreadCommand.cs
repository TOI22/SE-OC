using System;

namespace SEOC.Plugin.Commands
{
    /// <summary>
    /// Abstract base class for commands that need to be executed on the main thread.
    /// </summary>
    public abstract class MainThreadCommand
    {
        /// <summary>
        /// Executes this command on the main game thread.
        /// </summary>
        public abstract void Execute();
    }
}
