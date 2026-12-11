namespace ObjectWorld.Core;

/// <summary>Where a stream subscription starts (Spec 14 §3).</summary>
public static class StreamOffset
{
    /// <summary>The oldest message still kept.</summary>
    public const long Start = 0;

    /// <summary>Only messages published from now on.</summary>
    public const long New = -1;
}
