namespace Nexus.Core.Backup;

/// <summary>One file to back up: where it is, and where it goes inside the game's snapshot folder.</summary>
/// <param name="FullPath">The file on disk.</param>
/// <param name="RelativePath">Its path inside a snapshot, with <c>/</c> separators.</param>
public sealed record KeybindFile(string FullPath, string RelativePath);
