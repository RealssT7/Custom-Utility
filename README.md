# Custom Utility

Three Unity editor tools: Play from Here, Selection Utility and Custom Console.

## Installation

Unity 2022.3 or newer, tested in Unity 6. Any of these works:

- Package Manager: Window > Package Manager > + > Install package from git URL, and paste `https://github.com/RealssT7/Custom-Utility.git#v1.0.0`. Without `#v1.0.0` it installs the latest version.
- Unity package: download `CustomUtility-1.0.0.unitypackage` from [Releases](https://github.com/RealssT7/Custom-Utility/releases/latest) and open it while the project is open.
- Copy `Assets/CustomUtility` into your project's `Assets` folder.

The tools have their own assembly definitions. Scripts without one need nothing extra; code in its own assembly definition needs a reference to `CustomUtility.Console` to add console commands.

## Play from Here

![The game starting with the player below the Scene view camera](Documentation~/play-from-here.gif)

A button in the Scene view toolbar. Click it to start the game with the player on the ground below the scene camera, facing the way the camera faces. Click it again during play to move the player to where the Scene view is now. In 2D or side view the player goes to the centre of the view and keeps its depth. A marker in the Scene view shows where the player will land. If the camera is under the ground, the player starts on top of it.

To start somewhere else, right-click a spot in the Scene view and choose Play from Here. The player starts standing on that spot (in 2D or side view, at that point and then down to the ground). During play the same item moves the player there.

The player is found automatically: an object tagged `Player` or named `PlayerCharacter`, or the only `CharacterController` or `PlayerInput` in the scene. To use another object or a prefab that is spawned at runtime, select it and choose Player > Use Selected in the menu under the button. The same menu sets the view (Auto, 3D, 2D or Side View) and turns off landing on the ground.

A movement script that keeps its own position can add this method. It is called after the player is moved:

```csharp
void OnPlayFromHere(Vector3 position, Quaternion rotation)
{
    _position = position;
    _velocity = Vector3.zero;
}
```

If the button doesn't show, turn it on in the Scene view's Overlays menu.

## Selection Utility

![Crates found by name, one left out, the rest renamed and replaced](Documentation~/selection-utility.gif)

Open it from Custom Utility > Selection Utility. The window has rules at the top, the objects they find in the middle, and what to do with them at the bottom.

- Rules: Name, Component, Tag, Layer, Prefab, Mesh, Material, Parent and Missing Script, each with its opposite (does not contain, is not under…). Combine several with Match All or Match Any. The list updates as you type. With no rules, the list is the current selection.
- List: untick an object to leave it out. Click a row to ping it, double-click to frame it. The ticked objects are outlined in the Scene view.
- Actions: Select, Rename or Replace the ticked objects. Rename shows every new name in the list and marks names that clash with a sibling. Replace keeps position, rotation, scale and parent and, if chosen, name, tag, layer and components. With References on, anything that linked to an old object links to its replacement. An object from the list can go in With: it stays as it is and the others are replaced with copies of it. Each action is one undo step; Ctrl+Enter applies it. After a rename or replace the list keeps the changed objects until Search Again.

Right-click an object in the Hierarchy and choose Select Similar to select everything with the same name (numbers ignored), prefab, mesh, material, components, tag or layer. The same options are under Similar to Selected in the window, where they fill in the rules.

## Custom Console

![Commands typed with suggestions while the game runs](Documentation~/custom-console.gif)

In the Editor and in development builds the console adds itself when the game starts, and the backquote key (`` ` ``) opens it. It doesn't use a Canvas or the Input System package, and it shows Unity's logs, warnings and errors with the command output.

Any method, property or field with the attribute becomes a command:

```csharp
[ConsoleCommand("spawn_crates", "Drops crates around the player")]
private static void SpawnCrates(int count) { ... }

[ConsoleCommand("glow", "Lights a beacon in a colour")]
private void Glow(Color colour) => GetComponent<Renderer>().material.color = colour;

[ConsoleCommand("gravity", "Gravity on the y axis")]
private static float Gravity { get => Physics.gravity.y; set => Physics.gravity = new Vector3(0, value, 0); }
```

Static members run straight away. A member of a component runs on the one in the scene; when there are several, each gets a number above it in the game, and typing or clicking the number picks it (or type `all`). Unity's own components can have commands too, through a static extension method:

```csharp
[ConsoleCommand("push", "Gives a Rigidbody a push, in metres per second")]
private static void Push(this Rigidbody body, Vector3 velocity) => body.AddForce(velocity, ForceMode.VelocityChange);
```

Leaving out the name uses the member's name in snake case. Commands can also be added from code with `CommandRegistry.Register(name, description, method)`.

- Typing lists the matching commands, and Tab completes and cycles through them. After the name, a line shows the value being typed and its format, and lists the choices for enums, true/false and object names.
- Values: numbers, text (in quotes when it has spaces and isn't the last value), true/false, enums, vectors as `1 2 3`, `1,2,3` or `(1, 2, 3)`, rotations as angles, colours as `#ff8800` or `orange`, and a GameObject or component by its object's name. Optional parameters and overloads work.
- Up and Down bring back earlier commands, kept between sessions. Esc closes the suggestions, then the console. The mouse wheel and Page Up/Down scroll, and dragging the bottom edge resizes. Clicking a log, warning or error shows its stack trace.
- Built in: `help`, `clear`, `timescale`, `scenes`, `load_scene`, `reload_scene`, `quit`, `player_teleport`, `player_position`, `push` (a Rigidbody) and `play_animation` (an Animator). `DefaultCommands.cs` has their code.
- `CustomConsole.IsOpen` and the `CustomConsole.OpenChanged` event let the game ignore its own keys while typing.

To change the key, size, colours or font, pause the game while it's open, or keep the console in release builds, add the Custom Console component to an object in the first scene and change its fields.

## License

MIT
