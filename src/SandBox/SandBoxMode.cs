namespace SandBox;

/// <summary>Content entry the sample host runs.</summary>
internal enum SandBoxMode
{
    /// <summary>Scene-driven showcase (default): loads the showcase scene and keeps it alive.</summary>
    Scene,

    /// <summary>Combined additive hand-test: loads the showcase scene and the additive combined scene; both stay
    /// active.</summary>
    CombinedAdditive,

    /// <summary>Combined switch hand-test: loads the showcase scene, then switches to the combined scene, which
    /// unloads the showcase scene.</summary>
    CombinedSwitch,

    /// <summary>Combined unload hand-test: loads both scenes additively, then unloads only the combined scene while
    /// the showcase scene stays active.</summary>
    CombinedUnloadAddon,

    /// <summary>Explicit scene self-check suite, including the intentional failure sample.</summary>
    SceneChecks,

    /// <summary>Legacy 2D carousel and mesh demo with the original texture/mesh preload.</summary>
    Legacy2D,
}
