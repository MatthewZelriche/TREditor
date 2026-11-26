using System;
using System.Collections.Generic;

public static class GlobalSettings
{
    private static readonly IReadOnlyList<float> GridPresets = Array.AsReadOnly(
        new[] { 0.125f, 0.25f, 0.5f, 1f, 2f, 4f, 8f, 16f }
    );
    private static readonly IReadOnlyList<float> AnglePresets = Array.AsReadOnly(
        new[] { 1f, 5f, 15f, 30f, 45f, 90f }
    );

    private static float? _gridSnapSize = 0.25f;
    private static float? _angleSnapDegrees = 15f;
    private static TransformSpace _componentTransformSpace = TransformSpace.World;

    public static event Action? Changed;
    public static event Action? ComponentTransformSpaceChanged;

    public static IReadOnlyList<float> GridSnapPresets => GridPresets;
    public static IReadOnlyList<float> AngleSnapPresets => AnglePresets;

    public static float VisibleGridSize { get; private set; } = 0.25f;

    public static TransformSpace ComponentTransformSpace
    {
        get => _componentTransformSpace;
        set
        {
            if (_componentTransformSpace == value)
            {
                return;
            }

            _componentTransformSpace = value;
            ComponentTransformSpaceChanged?.Invoke();
        }
    }

    public static float? GridSnapSize
    {
        get => _gridSnapSize;
        set
        {
            if (_gridSnapSize == value)
            {
                return;
            }

            _gridSnapSize = value;
            if (value is { } size)
            {
                VisibleGridSize = size;
            }
            Changed?.Invoke();
        }
    }

    public static float? AngleSnapDegrees
    {
        get => _angleSnapDegrees;
        set
        {
            if (_angleSnapDegrees == value)
            {
                return;
            }

            _angleSnapDegrees = value;
            Changed?.Invoke();
        }
    }
}
