using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;

// A set of defined keybinds
public sealed class Keybindings
{
    private const string Section = "keybindings";

    private readonly List<KeybindAction> _actions;
    private readonly Dictionary<StringName, InputEventWithModifiers?> _bindings = [];

    public Keybindings(IEnumerable<KeybindAction> actions)
    {
        _actions = [.. actions];
        foreach (KeybindAction action in _actions)
        {
            if (!InputMap.HasAction(action.Id))
            {
                InputMap.AddAction(action.Id);
            }
            Apply(action.Id, action.DefaultBinding);
        }
    }

    // Creates keybindings for actions, applies any bindings saved at path, and saves back to path
    // whenever a binding changes.
    public static Keybindings LoadOrCreate(IEnumerable<KeybindAction> actions, string path)
    {
        Keybindings keybindings = new(actions);
        Error loadError = keybindings.Load(path);
        if (loadError is not (Error.Ok or Error.FileNotFound))
        {
            GD.PushError($"Could not load keybindings from {path}: {loadError}");
        }

        keybindings.Changed += () =>
        {
            Error saveError = keybindings.Save(path);
            if (saveError != Error.Ok)
            {
                GD.PushError($"Could not save keybindings to {path}: {saveError}");
            }
        };
        return keybindings;
    }

    // Raised whenever any binding changes.
    public event Action? Changed;

    public IReadOnlyList<KeybindAction> Actions => _actions;

    // Returns a binding holding only the physical key or mouse button and modifiers of event, or
    // null for events that cannot form a binding, such as releases, echoes and lone modifier keys.
    public static InputEventWithModifiers? BindingFromEvent(InputEvent @event)
    {
        InputEventWithModifiers? binding = @event switch
        {
            InputEventKey
            {
                Pressed: true,
                Echo: false,
                PhysicalKeycode: not (Key.None or Key.Ctrl or Key.Shift or Key.Alt or Key.Meta),
            } key => new InputEventKey { PhysicalKeycode = key.PhysicalKeycode },
            InputEventMouseButton { Pressed: true } button => new InputEventMouseButton
            {
                ButtonIndex = button.ButtonIndex,
            },
            _ => null,
        };
        if (binding is not null)
        {
            CopyModifiers((InputEventWithModifiers)@event, binding);
        }
        return binding;
    }

    // Describes binding using the key labels of the user's keyboard layout, e.g. "Ctrl+W" for the
    // physical Z key on AZERTY.
    public static string GetDisplayText(InputEventWithModifiers binding)
    {
        return ToDisplayEvent(binding).AsText();
    }

    // Returns an equivalent event identified by key label rather than position, for display only.
    public static InputEventWithModifiers ToDisplayEvent(InputEventWithModifiers binding)
    {
        if (binding is not InputEventKey key)
        {
            return binding;
        }

        // The headless display server cannot query keyboard layouts.
        Key label =
            DisplayServer.GetName() == "headless"
                ? Key.None
                : DisplayServer.KeyboardGetLabelFromPhysical(key.PhysicalKeycode);
        InputEventKey display = new()
        {
            Keycode = label == Key.None ? key.PhysicalKeycode : label,
        };
        CopyModifiers(key, display);
        return display;
    }

    public InputEventWithModifiers? GetBinding(StringName actionId)
    {
        return _bindings[actionId];
    }

    // Binds actionId to binding, or leaves it unbound when binding is null.
    public void SetBinding(StringName actionId, InputEventWithModifiers? binding)
    {
        Debug.Assert(_bindings.ContainsKey(actionId));
        Apply(actionId, binding);
        Changed?.Invoke();
    }

    public KeybindAction? FindActionBoundTo(InputEventWithModifiers binding)
    {
        return _actions.FirstOrDefault(action =>
            _bindings[action.Id]?.IsMatch(binding, exactMatch: true) == true
        );
    }

    public void ResetToDefaults()
    {
        foreach (KeybindAction action in _actions)
        {
            Apply(action.Id, action.DefaultBinding);
        }
        Changed?.Invoke();
    }

    public Error Save(string path)
    {
        ConfigFile config = new();
        foreach (KeybindAction action in _actions)
        {
            // An empty string records that the user deliberately left the action unbound.
            InputEventWithModifiers? binding = _bindings[action.Id];
            config.SetValue(Section, action.Id, binding is null ? "" : (Variant)binding);
        }
        return config.Save(path);
    }

    // Loads bindings saved by Save. Actions missing from the file or saved with an invalid binding
    // keep their default binding.
    public Error Load(string path)
    {
        ConfigFile config = new();
        Error error = config.Load(path);
        if (error != Error.Ok)
        {
            return error;
        }

        foreach (KeybindAction action in _actions)
        {
            if (config.HasSectionKey(Section, action.Id))
            {
                Variant value = config.GetValue(Section, action.Id);
                InputEventWithModifiers? binding = value.VariantType switch
                {
                    Variant.Type.String => null,
                    _ when value.Obj is InputEventWithModifiers saved && IsValidBinding(saved) =>
                        saved,
                    _ => action.DefaultBinding,
                };
                Apply(action.Id, binding);
            }
        }
        Changed?.Invoke();
        return Error.Ok;
    }

    // Keys must be bound by physical position so bindings follow key placement across layouts.
    private static bool IsValidBinding(InputEventWithModifiers binding)
    {
        return binding
            is InputEventMouseButton
                or InputEventKey { Keycode: Key.None, PhysicalKeycode: not Key.None };
    }

    private static void CopyModifiers(InputEventWithModifiers source, InputEventWithModifiers target)
    {
        target.CtrlPressed = source.CtrlPressed;
        target.ShiftPressed = source.ShiftPressed;
        target.AltPressed = source.AltPressed;
        target.MetaPressed = source.MetaPressed;
    }

    private void Apply(StringName actionId, InputEventWithModifiers? binding)
    {
        Debug.Assert(binding is null || IsValidBinding(binding));
        _bindings[actionId] = binding;
        InputMap.ActionEraseEvents(actionId);
        if (binding is not null)
        {
            InputMap.ActionAddEvent(actionId, binding);
        }
    }
}
