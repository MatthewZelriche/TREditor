internal static class ComponentSelectionMetrics
{
    public const float MutedVertexRadiusPixels = 4f;
    public const float ActiveVertexRadiusPixels = 6f;
    public const float VertexPickRadiusPixels = 6f;
    public const float MutedEdgeRadiusPixels = 1.5f;
    public const float ActiveEdgeRadiusPixels = 2.5f;
    public const float EdgePickRadiusPixels = 2.5f;

    public static float GetPickRadiusPixels(SelectionMode mode)
    {
        return mode switch
        {
            SelectionMode.Vertex => VertexPickRadiusPixels,
            SelectionMode.Edge => EdgePickRadiusPixels,
            _ => throw new System.ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }
}
