namespace SilkEngine.Rendering;

internal static class ForwardCameraSelection
{
    internal static int Select(ReadOnlySpan<CameraCandidate> candidates)
    {
        int winner = -1;
        for (int i = 0; i < candidates.Length; i++)
            if (winner < 0 || candidates[i].Priority > candidates[winner].Priority)
                winner = i;
        return winner;
    }
}
