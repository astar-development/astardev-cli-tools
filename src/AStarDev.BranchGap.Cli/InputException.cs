namespace AStarDev.BranchGap.Cli;

/// <summary>A problem with what the user supplied; the message is shown as it is and the exit code is <see cref="BranchGapCommand.BadInput"/>.</summary>
internal sealed class InputException(string message) : Exception(message);
