using System.IO;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

namespace TREditor.Tests;

[TestSuite]
public sealed class KeybindingsTest
{
    private static InputEventKey CtrlA() => new() { PhysicalKeycode = Key.A, CtrlPressed = true };

    private static InputEventMouseButton ShiftMouse4() =>
        new() { ButtonIndex = MouseButton.Xbutton1, ShiftPressed = true };

    private static Keybindings CreateKeybindings()
    {
        return new Keybindings([
            new KeybindAction("test_first", "First", CtrlA()),
            new KeybindAction("test_second", "Second", null),
        ]);
    }

    private static bool Matches(InputEventWithModifiers? binding, InputEvent expected)
    {
        return binding?.IsMatch(expected, exactMatch: true) == true;
    }

    private static string CreateTempPath()
    {
        return Path.Combine(
            Path.GetTempPath(),
            $"treditor_keybindings_{Path.GetRandomFileName()}.cfg"
        );
    }

    [TestCase]
    [RequireGodotRuntime]
    public void StartsWithDefaultsAppliedToInputMap()
    {
        Keybindings keybindings = CreateKeybindings();

        AssertThat(Matches(keybindings.GetBinding("test_first"), CtrlA())).IsTrue();
        AssertThat(keybindings.GetBinding("test_second") is null).IsTrue();
        AssertThat(InputMap.EventIsAction(CtrlA(), "test_first", exactMatch: true)).IsTrue();
        AssertThat(InputMap.ActionGetEvents("test_second").Count).IsEqual(0);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void MatchesByPhysicalPositionRegardlessOfLayout()
    {
        CreateKeybindings();

        // On AZERTY the physical A key produces the logical Q keycode.
        InputEventKey azertyPress = new()
        {
            Keycode = Key.Q,
            PhysicalKeycode = Key.A,
            CtrlPressed = true,
            Pressed = true,
        };
        InputEventKey logicalAOnOtherKey = new()
        {
            Keycode = Key.A,
            PhysicalKeycode = Key.Q,
            CtrlPressed = true,
            Pressed = true,
        };

        AssertThat(InputMap.EventIsAction(azertyPress, "test_first", exactMatch: true)).IsTrue();
        AssertThat(InputMap.EventIsAction(logicalAOnOtherKey, "test_first", exactMatch: true))
            .IsFalse();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void SetBindingUpdatesInputMapAndFindsConflicts()
    {
        Keybindings keybindings = CreateKeybindings();

        keybindings.SetBinding("test_second", ShiftMouse4());

        AssertThat(InputMap.EventIsAction(ShiftMouse4(), "test_second", exactMatch: true)).IsTrue();
        AssertThat(keybindings.FindConflicts(keybindings.Actions[0], ShiftMouse4())[0].Id)
            .IsEqual("test_second");
        AssertThat(keybindings.FindConflicts(keybindings.Actions[1], CtrlA())[0].Id)
            .IsEqual("test_first");
        AssertThat(
                keybindings
                    .FindConflicts(
                        keybindings.Actions[1],
                        new InputEventKey { PhysicalKeycode = Key.A }
                    )
                    .Length
            )
            .IsEqual(0);
    }

    [TestCase]
    [RequireGodotRuntime]
    public void ExactMatchRejectsExtraModifiers()
    {
        CreateKeybindings();

        InputEventKey ctrlShiftA = new()
        {
            PhysicalKeycode = Key.A,
            CtrlPressed = true,
            ShiftPressed = true,
        };

        AssertThat(InputMap.EventIsAction(ctrlShiftA, "test_first", exactMatch: true)).IsFalse();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void SaveAndLoadRoundTripsBindingsIncludingUnbound()
    {
        string path = CreateTempPath();
        try
        {
            Keybindings saved = CreateKeybindings();
            saved.SetBinding("test_first", null);
            saved.SetBinding("test_second", ShiftMouse4());
            AssertThat(saved.Save(path)).IsEqual(Error.Ok);

            Keybindings loaded = CreateKeybindings();
            AssertThat(loaded.Load(path)).IsEqual(Error.Ok);

            AssertThat(loaded.GetBinding("test_first") is null).IsTrue();
            AssertThat(Matches(loaded.GetBinding("test_second"), ShiftMouse4())).IsTrue();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void LoadingLogicalKeyBindingFallsBackToDefault()
    {
        string path = CreateTempPath();
        try
        {
            ConfigFile config = new();
            config.SetValue("keybindings", "test_first", new InputEventKey { Keycode = Key.B });
            AssertThat(config.Save(path)).IsEqual(Error.Ok);

            Keybindings keybindings = CreateKeybindings();
            AssertThat(keybindings.Load(path)).IsEqual(Error.Ok);

            AssertThat(Matches(keybindings.GetBinding("test_first"), CtrlA())).IsTrue();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void LoadOrCreateSavesEveryChange()
    {
        string path = CreateTempPath();
        try
        {
            Keybindings keybindings = Keybindings.LoadOrCreate(CreateKeybindings().Actions, path);
            keybindings.SetBinding("test_second", ShiftMouse4());

            Keybindings reloaded = Keybindings.LoadOrCreate(CreateKeybindings().Actions, path);

            AssertThat(Matches(reloaded.GetBinding("test_second"), ShiftMouse4())).IsTrue();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void LoadingMissingFileKeepsDefaults()
    {
        Keybindings keybindings = CreateKeybindings();

        Error error = keybindings.Load(Path.Combine(Path.GetTempPath(), "treditor_missing.cfg"));

        AssertThat(error).IsEqual(Error.FileNotFound);
        AssertThat(Matches(keybindings.GetBinding("test_first"), CtrlA())).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void BindingFromEventKeepsOnlyPhysicalKeyAndModifiers()
    {
        AssertThat(
                Keybindings.BindingFromEvent(
                    new InputEventKey { PhysicalKeycode = Key.Ctrl, Pressed = true }
                )
                    is null
            )
            .IsTrue();
        AssertThat(
                Keybindings.BindingFromEvent(
                    new InputEventKey { PhysicalKeycode = Key.Z, Pressed = false }
                )
                    is null
            )
            .IsTrue();

        InputEventWithModifiers? binding = Keybindings.BindingFromEvent(
            new InputEventKey
            {
                Keycode = Key.W,
                PhysicalKeycode = Key.Z,
                Pressed = true,
                CtrlPressed = true,
            }
        );

        InputEventKey key = (InputEventKey)binding!;
        AssertThat(key.Keycode).IsEqual(Key.None);
        AssertThat(key.PhysicalKeycode).IsEqual(Key.Z);
        AssertThat(key.CtrlPressed).IsTrue();
        AssertThat(key.IsPressed()).IsFalse();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void DisplayTextShowsKeyLabelInsteadOfPhysicalMarker()
    {
        AssertThat(Keybindings.GetDisplayText(CtrlA())).IsEqual("Ctrl+A");
        AssertThat(Keybindings.GetDisplayText(ShiftMouse4())).IsEqual(ShiftMouse4().AsText());
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AppActionDefaultsDoNotConflict()
    {
        Keybindings keybindings = new(AppActions.All);

        foreach (KeybindAction action in AppActions.All)
        {
            if (action.DefaultBinding is not null)
            {
                AssertThat(keybindings.FindConflicts(action, action.DefaultBinding).Length)
                    .IsEqual(0);
            }
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AShortcutCanBeSharedAcrossDisjointModes()
    {
        Keybindings keybindings = new(AppActions.All);
        InputEventWithModifiers binding = AppActions.MergeVertices.DefaultBinding!;
        keybindings.SetBinding(AppActions.Bevel.Id, binding);
        AssertThat(Matches(keybindings.GetBinding(AppActions.MergeVertices.Id), binding)).IsTrue();
        AssertThat(Matches(keybindings.GetBinding(AppActions.Bevel.Id), binding)).IsTrue();

        AssertThat(keybindings.FindConflicts(AppActions.Transform, binding).Length).IsEqual(2);
        keybindings.SetBinding(AppActions.Transform.Id, binding);
        AssertThat(keybindings.GetBinding(AppActions.Bevel.Id) is null).IsTrue();
        AssertThat(keybindings.GetBinding(AppActions.MergeVertices.Id) is null).IsTrue();
        keybindings.ResetToDefaults();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void AnOlderSavedOverrideTakesPrecedenceOverANewToolDefault()
    {
        string path = CreateTempPath();
        try
        {
            using ConfigFile config = new();
            InputEventWithModifiers binding = AppActions.MergeVertices.DefaultBinding!;
            config.SetValue("keybindings", AppActions.Undo.Id, binding);
            AssertThat(config.Save(path)).IsEqual(Error.Ok);

            Keybindings keybindings = new(AppActions.All);
            AssertThat(keybindings.Load(path)).IsEqual(Error.Ok);
            AssertThat(Matches(keybindings.GetBinding(AppActions.Undo.Id), binding)).IsTrue();
            AssertThat(keybindings.GetBinding(AppActions.MergeVertices.Id) is null).IsTrue();
            keybindings.ResetToDefaults();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestCase]
    [RequireGodotRuntime]
    public void TransformModesHaveExpectedDefaultBindings()
    {
        Keybindings keybindings = new(AppActions.All);

        AssertThat(
                Matches(
                    keybindings.GetBinding(AppActions.TransformRotate.Id),
                    new InputEventKey { PhysicalKeycode = Key.R }
                )
            )
            .IsTrue();
        AssertThat(
                Matches(
                    keybindings.GetBinding(AppActions.TransformTranslate.Id),
                    new InputEventKey { PhysicalKeycode = Key.T }
                )
            )
            .IsTrue();
        AssertThat(
                Matches(
                    keybindings.GetBinding(AppActions.TransformScale.Id),
                    new InputEventKey { PhysicalKeycode = Key.Y }
                )
            )
            .IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void SelectionModesHaveExpectedDefaultBindings()
    {
        Keybindings keybindings = new(AppActions.All);

        AssertThat(
                Matches(
                    keybindings.GetBinding(AppActions.SelectionObject.Id),
                    new InputEventKey { PhysicalKeycode = Key.Key1 }
                )
            )
            .IsTrue();
        AssertThat(
                Matches(
                    keybindings.GetBinding(AppActions.SelectionVertex.Id),
                    new InputEventKey { PhysicalKeycode = Key.Key2 }
                )
            )
            .IsTrue();
        AssertThat(
                Matches(
                    keybindings.GetBinding(AppActions.SelectionEdge.Id),
                    new InputEventKey { PhysicalKeycode = Key.Key3 }
                )
            )
            .IsTrue();
        AssertThat(
                Matches(
                    keybindings.GetBinding(AppActions.SelectionFace.Id),
                    new InputEventKey { PhysicalKeycode = Key.Key4 }
                )
            )
            .IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void MovementBindingStaysPressedWithExtraModifiers()
    {
        new Keybindings(AppActions.All);

        InputEventKey shiftW = new()
        {
            PhysicalKeycode = Key.W,
            ShiftPressed = true,
            Pressed = true,
        };

        AssertThat(shiftW.IsActionPressed(AppActions.CameraForward.Id)).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void DispatcherRunsHandlerOfTriggeredAction()
    {
        CreateKeybindings();
        ShortcutDispatcher dispatcher = new();
        int firstCount = 0;
        int secondCount = 0;
        dispatcher.Register("test_first", () => firstCount++);
        dispatcher.Register("test_second", () => secondCount++);

        InputEventKey press = CtrlA();
        press.Pressed = true;
        InputEventKey echo = CtrlA();
        echo.Pressed = true;
        echo.Echo = true;

        AssertThat(dispatcher.TryDispatch(press)).IsTrue();
        AssertThat(dispatcher.TryDispatch(echo)).IsFalse();
        AssertThat(dispatcher.TryDispatch(ShiftMouse4())).IsFalse();
        AssertThat(firstCount).IsEqual(1);
        AssertThat(secondCount).IsEqual(0);
    }
}
