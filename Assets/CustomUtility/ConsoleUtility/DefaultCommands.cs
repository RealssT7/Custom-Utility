using System;
using System.Collections.Generic;
using System.Linq;
using CustomUtility.ConsoleUtility.Attributes;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CustomUtility.ConsoleUtility
{
    public static class DefaultCommands
    {
        [ConsoleCommand("help", "Lists the commands, or explains one")]
        private static string Help(string command = null)
        {
            if (!string.IsNullOrWhiteSpace(command)) return Explain(command.Trim());

            var groups = CommandRegistry.Groups.ToList();
            var column = Mathf.Min(30, groups.Max(g => CommandRegistry.UsageOf(g).Length) + 2);
            return string.Join("\n", groups.Select(group =>
            {
                var name = group[0].Name;
                var usage = CommandRegistry.UsageOf(group);
                return CustomConsole.Accent(name) + usage.Substring(name.Length) +
                       new string(' ', Mathf.Max(2, column - usage.Length)) + CustomConsole.Dim(CommandRegistry.DescriptionOf(group));
            }));
        }

        [ConsoleCommand("clear", "Clears the console")]
        private static void Clear()
        {
            if (CustomConsole.Instance != null) CustomConsole.Instance.Clear();
        }

        [ConsoleCommand("timescale", "Game speed, 1 is normal")]
        private static float TimeScale
        {
            get => Time.timeScale;
            set => Time.timeScale = Mathf.Max(0, value);
        }

        [ConsoleCommand("scenes", "Lists the scenes in the build settings")]
        private static string Scenes()
        {
            var count = SceneManager.sceneCountInBuildSettings;
            if (count == 0) return "No scenes in the build settings";
            var current = SceneManager.GetActiveScene().buildIndex;
            return string.Join("\n", Enumerable.Range(0, count).Select(index =>
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(index));
                return $"{index,3}  {name}" + (index == current ? CustomConsole.Dim("  current") : "");
            }));
        }

        [ConsoleCommand("load_scene", "Loads a scene by name or build index")]
        private static void LoadScene(string scene)
        {
            if (int.TryParse(scene, out var index))
            {
                if (index < 0 || index >= SceneManager.sceneCountInBuildSettings)
                    throw new ArgumentException($"No scene at index {index}");
                SceneManager.LoadScene(index);
                return;
            }

            if (!Application.CanStreamedLevelBeLoaded(scene))
                throw new ArgumentException($"'{scene}' is not in the build settings");
            SceneManager.LoadScene(scene);
        }

        [ConsoleCommand("reload_scene", "Starts the current scene again")]
        private static void ReloadScene()
        {
            var scene = SceneManager.GetActiveScene();
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(scene.buildIndex);
#endif
        }

        [ConsoleCommand("quit", "Quits the game")]
        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        [ConsoleCommand("player_teleport", "Moves the object tagged Player")]
        private static string Teleport(Vector3 position)
        {
            var player = Player();
            if (player.TryGetComponent<CharacterController>(out var controller) && controller.enabled)
            {
                controller.enabled = false;
                player.transform.position = position;
                controller.enabled = true;
            }
            else
            {
                player.transform.position = position;
            }

            if (player.TryGetComponent<Rigidbody>(out var body))
            {
                body.position = position;
                if (!body.isKinematic)
#if UNITY_6000_0_OR_NEWER
                    body.linearVelocity = Vector3.zero;
#else
                    body.velocity = Vector3.zero;
#endif
            }

            if (player.TryGetComponent<Rigidbody2D>(out var body2D))
            {
                body2D.position = position;
                if (body2D.bodyType == RigidbodyType2D.Dynamic)
#if UNITY_6000_0_OR_NEWER
                    body2D.linearVelocity = Vector2.zero;
#else
                    body2D.velocity = Vector2.zero;
#endif
            }

            return $"Moved {player.name} to {CommandParser.Show(position)}";
        }

        [ConsoleCommand("push", "Gives a Rigidbody a push, in metres per second")]
        private static void Push(this Rigidbody body, Vector3 velocity)
        {
            if (body.isKinematic) throw new InvalidOperationException($"{body.name} is kinematic, so a push doesn't move it");
            body.AddForce(velocity, ForceMode.VelocityChange);
        }

        [ConsoleCommand("play_animation", "Plays an Animator state by name")]
        private static void PlayAnimation(this Animator animator, string state)
        {
            if (animator.runtimeAnimatorController == null)
                throw new InvalidOperationException($"{animator.name} has no Animator Controller");

            var hash = Animator.StringToHash(state);
            for (var layer = 0; layer < animator.layerCount; layer++)
            {
                if (!animator.HasState(layer, hash)) continue;
                animator.Play(hash, layer);
                return;
            }

            throw new ArgumentException($"{animator.name} has no state '{state}'");
        }

        [ConsoleCommand("player_position", "Where the object tagged Player is")]
        private static Vector3 PlayerPosition() => Player().transform.position;

        private static GameObject Player()
        {
            var player = GameObject.FindWithTag("Player");
            if (player == null) throw new InvalidOperationException("No object is tagged Player");
            return player;
        }

        private static string Explain(string name)
        {
            if (!CommandRegistry.TryGet(name, out var overloads))
            {
                var guess = CommandRegistry.Closest(name);
                throw new ArgumentException(guess == null ? $"Unknown command '{name}'" : $"Unknown command '{name}'. Did you mean {guess}?");
            }

            var lines = new List<string>();
            var description = CommandRegistry.DescriptionOf(overloads);
            if (description.Length > 0) lines.Add(description);
            foreach (var command in overloads)
            {
                lines.Add(CustomConsole.Accent(command.Usage));
                var width = command.Parameters.Count == 0 ? 0 : command.Parameters.Max(p => p.Name.Length);
                foreach (var parameter in command.Parameters)
                    lines.Add("  " + parameter.Name.PadRight(width + 2) +
                              CustomConsole.Dim(CommandParser.Describe(parameter.Type) + (parameter.Optional ? ", optional" : "")));
            }

            return string.Join("\n", lines);
        }
    }
}
