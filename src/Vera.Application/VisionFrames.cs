namespace Vera.Application;

/// <summary>Where VERA saves frames and whether it does (<c>Vision:Frames</c>), so Vision Lab can be pointed at them.</summary>
public sealed record VisionFrames(string Folder, bool Save);
