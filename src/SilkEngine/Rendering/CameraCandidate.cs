namespace SilkEngine.Rendering;

/// <summary>One valid scene camera, before any pipeline selects a view.</summary>
public readonly record struct CameraCandidate(
    Float4x4 View,
    float VerticalFovDegrees,
    float Near,
    float Far,
    int Priority
);
