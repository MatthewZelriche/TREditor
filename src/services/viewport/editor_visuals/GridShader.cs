using Godot;

public partial class GridShader : MeshInstance3D
{
    private const string ShaderPath =
        "res://vendor/bgolus-grid-shader/pristine_major_minor_grid.gdshader";

    public override void _Ready()
    {
        Mesh = new QuadMesh { Size = new Vector2(2, 2), Orientation = PlaneMesh.OrientationEnum.Z };

        Shader shader = GD.Load<Shader>(ShaderPath);
        if (shader == null)
        {
            GD.PushError($"Grid shader was not found at {ShaderPath}.");
            return;
        }

        MaterialOverride = new ShaderMaterial { Shader = shader };
        ApplyGridSize();
        GlobalSettings.Changed += ApplyGridSize;
        CastShadow = ShadowCastingSetting.Off;
        GIMode = GIModeEnum.Disabled;
        RenderingServer.InstanceSetIgnoreCulling(GetInstance(), true);
    }

    public override void _ExitTree()
    {
        GlobalSettings.Changed -= ApplyGridSize;
    }

    private void ApplyGridSize()
    {
        ((ShaderMaterial)MaterialOverride).SetShaderParameter(
            "grid_scale",
            GlobalSettings.VisibleGridSize
        );
    }
}
