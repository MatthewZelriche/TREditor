using Godot;

public partial class TitleBar : PanelContainer {
    public override void _Ready()
    {
        GetNode<Control>("Contents").MouseFilter = MouseFilterEnum.Ignore;
        GetNode<Control>("Contents/LeftSpacer").MouseFilter = MouseFilterEnum.Ignore;
        GetNode<Control>("Contents/Title").MouseFilter = MouseFilterEnum.Ignore;
        GetNode<Control>("Contents/RightSpacer").MouseFilter = MouseFilterEnum.Ignore;
        GuiInput += OnGuiInput;
    }

    private void OnGuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            DisplayServer.WindowStartDrag(GetWindow().GetWindowId());
            AcceptEvent();
        }
    }
}
