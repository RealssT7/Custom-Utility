using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CustomUtility.ConsoleUtility
{
    public static class CommandParser
    {
        public readonly struct Token
        {
            public readonly string Text;
            public readonly int Start;
            public readonly int End;
            public readonly bool Quoted;
            public readonly bool Grouped;

            public Token(string text, int start, int end, bool quoted, bool grouped)
            {
                Text = text;
                Start = start;
                End = end;
                Quoted = quoted;
                Grouped = grouped;
            }
        }

        public sealed class InputState
        {
            public bool InName = true;
            public string Name = "";
            public IReadOnlyList<Command> Overloads;
            public Command Command;
            public int Parameter = -1;
            public string Token = "";
            public int TokenStart;
        }

        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly char[] Separators = { ',', ' ', '\t' };

        public static List<Token> Tokenize(string input)
        {
            var tokens = new List<Token>();
            var i = 0;
            while (i < input.Length)
            {
                if (char.IsWhiteSpace(input[i]))
                {
                    i++;
                    continue;
                }

                var start = i;
                if (input[i] == '"')
                {
                    var close = input.IndexOf('"', i + 1);
                    var stop = close < 0 ? input.Length : close;
                    i = close < 0 ? input.Length : close + 1;
                    tokens.Add(new Token(input.Substring(start + 1, stop - start - 1), start, i, true, true));
                    continue;
                }

                var depth = 0;
                while (i < input.Length && (depth > 0 || !char.IsWhiteSpace(input[i])))
                {
                    if (input[i] == '(' || input[i] == '[') depth++;
                    else if ((input[i] == ')' || input[i] == ']') && depth > 0) depth--;
                    i++;
                }

                var text = input.Substring(start, i - start);
                tokens.Add(new Token(text, start, i, false, text.IndexOf(',') >= 0 || text[0] == '(' || text[0] == '['));
            }

            return tokens;
        }

        public static InputState Analyze(string input)
        {
            var state = new InputState { TokenStart = input.Length };
            var tokens = Tokenize(input);
            var typingNew = tokens.Count == 0 || tokens[tokens.Count - 1].End < input.Length;
            if (tokens.Count == 0) return state;

            if (tokens.Count == 1 && !typingNew)
            {
                state.Name = state.Token = tokens[0].Text;
                state.TokenStart = tokens[0].Start;
                return state;
            }

            state.InName = false;
            state.Name = tokens[0].Text;
            if (!CommandRegistry.TryGet(state.Name, out var overloads)) return state;

            state.Overloads = overloads;
            var args = tokens.GetRange(1, tokens.Count - 1);
            var done = typingNew ? args.Count : args.Count - 1;
            if (!typingNew)
            {
                state.Token = args[args.Count - 1].Text;
                state.TokenStart = args[args.Count - 1].Start;
            }

            foreach (var command in overloads)
            {
                var index = ParameterAt(command, args, done);
                if (index < 0) continue;
                state.Command = command;
                state.Parameter = index;
                return state;
            }

            state.Command = overloads[overloads.Count - 1];
            return state;
        }

        public static bool TryResolve(string line, out Command command, out object[] values, out string error)
        {
            command = null;
            values = null;
            error = null;
            var tokens = Tokenize(line);
            if (tokens.Count == 0)
            {
                error = "Nothing to run";
                return false;
            }

            var name = tokens[0].Text;
            if (!CommandRegistry.TryGet(name, out var overloads))
            {
                var guess = CommandRegistry.Closest(name);
                error = guess == null
                    ? $"Unknown command '{name}'. Type help to see the commands."
                    : $"Unknown command '{name}'. Did you mean {guess}?";
                return false;
            }

            var args = tokens.GetRange(1, tokens.Count - 1);
            string problem = null;
            foreach (var candidate in overloads)
            {
                if (TryBind(candidate, line, args, out values, out var reason, out var wrongCount))
                {
                    command = candidate;
                    return true;
                }

                if (!wrongCount && problem == null) problem = reason;
            }

            values = null;
            error = problem ?? "Usage: " + CommandRegistry.UsageOf(overloads);
            return false;
        }

        public static bool Supports(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            return type == typeof(string) || type == typeof(bool) || type == typeof(char) || type.IsEnum ||
                   IsWhole(type) || IsFraction(type) || Width(type) > 1 || type == typeof(Color) ||
                   type == typeof(GameObject) || typeof(Component).IsAssignableFrom(type);
        }

        public static bool TryConvert(string text, Type type, out object value, out string problem)
        {
            value = null;
            problem = null;
            var underlying = Nullable.GetUnderlyingType(type);
            if (underlying != null)
            {
                if (text.Equals("null", StringComparison.OrdinalIgnoreCase)) return true;
                type = underlying;
            }

            if (type == typeof(string))
            {
                value = text;
                return true;
            }

            if (type == typeof(bool))
            {
                switch (text.ToLowerInvariant())
                {
                    case "true": case "1": case "yes": case "on":
                        value = true;
                        return true;
                    case "false": case "0": case "no": case "off":
                        value = false;
                        return true;
                }

                problem = $"'{text}' is not true or false";
                return false;
            }

            if (type == typeof(char))
            {
                if (text.Length == 1)
                {
                    value = text[0];
                    return true;
                }

                problem = $"'{text}' is not one character";
                return false;
            }

            if (type.IsEnum)
            {
                var name = Enum.GetNames(type).FirstOrDefault(n => n.Equals(text, StringComparison.OrdinalIgnoreCase));
                if (name != null)
                {
                    value = Enum.Parse(type, name);
                    return true;
                }

                if (long.TryParse(text, NumberStyles.Integer, Invariant, out var number))
                {
                    value = Enum.ToObject(type, number);
                    return true;
                }

                problem = $"'{text}' is not {JoinOr(Enum.GetNames(type))}";
                return false;
            }

            if (IsWhole(type))
            {
                if (!decimal.TryParse(text, NumberStyles.Integer, Invariant, out var whole))
                {
                    problem = $"'{text}' is not a whole number";
                    return false;
                }

                try
                {
                    value = Convert.ChangeType(whole, type, Invariant);
                    return true;
                }
                catch (OverflowException)
                {
                    problem = $"{text} is out of range for {type.Name}";
                    return false;
                }
            }

            if (IsFraction(type))
            {
                if (double.TryParse(text, NumberStyles.Float, Invariant, out var number))
                {
                    value = Convert.ChangeType(number, type, Invariant);
                    return true;
                }

                problem = $"'{text}' is not a number";
                return false;
            }

            if (Width(type) > 1)
            {
                var numbers = Numbers(text);
                if (numbers == null || numbers.Length != Width(type))
                {
                    problem = $"'{text}' is not {Describe(type)}";
                    return false;
                }

                value = Vector(type, numbers);
                return true;
            }

            if (type == typeof(Color))
            {
                if (ColorUtility.TryParseHtmlString(text, out var color) ||
                    !text.StartsWith("#") && ColorUtility.TryParseHtmlString("#" + text, out color))
                {
                    value = color;
                    return true;
                }

                var numbers = Numbers(text);
                if (numbers != null && (numbers.Length == 3 || numbers.Length == 4))
                {
                    value = new Color(numbers[0], numbers[1], numbers[2], numbers.Length == 4 ? numbers[3] : 1);
                    return true;
                }

                problem = $"'{text}' is not a colour";
                return false;
            }

            if (type == typeof(GameObject))
            {
                var found = FindObject(text, null);
                if (found != null)
                {
                    value = found;
                    return true;
                }

                problem = $"No object named '{text}'";
                return false;
            }

            if (typeof(Component).IsAssignableFrom(type))
            {
                var found = FindObject(text, type);
                if (found != null)
                {
                    value = found.GetComponent(type);
                    return true;
                }

                problem = $"No object named '{text}' with {type.Name}";
                return false;
            }

            problem = $"{type.Name} values are not supported";
            return false;
        }

        public static string Describe(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type == typeof(string)) return "text";
            if (type == typeof(bool)) return "true or false";
            if (type == typeof(char)) return "one character";
            if (IsWhole(type)) return "whole number";
            if (IsFraction(type)) return "number";
            if (type == typeof(Vector2) || type == typeof(Vector2Int)) return "x y";
            if (type == typeof(Vector3) || type == typeof(Vector3Int)) return "x y z";
            if (type == typeof(Vector4)) return "x y z w";
            if (type == typeof(Quaternion)) return "x y z angles";
            if (type == typeof(Color)) return "#RRGGBB or a colour name";
            if (type == typeof(GameObject)) return "object name";
            if (typeof(Component).IsAssignableFrom(type)) return $"name of an object with {type.Name}";
            if (type.IsEnum)
            {
                var names = Enum.GetNames(type);
                return names.Length <= 4 ? JoinOr(names) : type.Name;
            }

            return type.Name;
        }

        public static List<string> ValueSuggestions(Type type, string typed, int max)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            IEnumerable<string> names;
            if (type == typeof(bool)) names = new[] { "true", "false" };
            else if (type.IsEnum) names = Enum.GetNames(type);
            else if (type == typeof(GameObject)) names = SceneObjects(typeof(Transform)).Select(c => c.name).OrderBy(n => n);
            else if (typeof(Component).IsAssignableFrom(type)) names = SceneObjects(type).Select(c => c.name).OrderBy(n => n);
            else return new List<string>();

            var list = names.Distinct().ToList();
            if (!string.IsNullOrEmpty(typed))
                list = list.Where(n => n.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                    .Concat(list.Where(n => !n.StartsWith(typed, StringComparison.OrdinalIgnoreCase) &&
                                            n.IndexOf(typed, StringComparison.OrdinalIgnoreCase) >= 0))
                    .ToList();

            return list.Take(max).Select(n => n.Any(char.IsWhiteSpace) ? $"\"{n}\"" : n).ToList();
        }

        public static string Show(object value)
        {
            switch (value)
            {
                case null: return null;
                case string text: return text;
                case bool flag: return flag ? "true" : "false";
                case float number: return Number(number);
                case double number: return Number(number);
                case Vector2 v: return $"({Number(v.x)}, {Number(v.y)})";
                case Vector3 v: return $"({Number(v.x)}, {Number(v.y)}, {Number(v.z)})";
                case Vector4 v: return $"({Number(v.x)}, {Number(v.y)}, {Number(v.z)}, {Number(v.w)})";
                case Vector2Int v: return $"({v.x}, {v.y})";
                case Vector3Int v: return $"({v.x}, {v.y}, {v.z})";
                case Quaternion q: return Show(q.eulerAngles);
                case Color c: return "#" + ColorUtility.ToHtmlStringRGBA(c);
                case Object o: return o != null ? o.name : "null";
                case IFormattable formattable: return formattable.ToString(null, Invariant);
                case IEnumerable items: return string.Join("\n", items.Cast<object>().Select(Show));
                default: return value.ToString();
            }
        }

        internal static int Width(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type == typeof(Vector2) || type == typeof(Vector2Int)) return 2;
            if (type == typeof(Vector3) || type == typeof(Vector3Int) || type == typeof(Quaternion)) return 3;
            if (type == typeof(Vector4)) return 4;
            return 1;
        }

        private static bool TryBind(Command command, string line, List<Token> args, out object[] values,
            out string problem, out bool wrongCount)
        {
            var parameters = command.Parameters;
            values = new object[parameters.Count];
            problem = null;
            wrongCount = false;
            var next = 0;

            for (var i = 0; i < parameters.Count; i++)
            {
                var parameter = parameters[i];
                if (next >= args.Count)
                {
                    if (parameter.Optional)
                    {
                        values[i] = parameter.Default;
                        continue;
                    }

                    wrongCount = true;
                    return false;
                }

                string text;
                if (IsRest(command, i))
                {
                    text = next == args.Count - 1 ? args[next].Text : line.Substring(args[next].Start).Trim();
                    next = args.Count;
                }
                else
                {
                    var width = args[next].Grouped ? 1 : Width(parameter.Type);
                    if (next + width > args.Count)
                    {
                        wrongCount = true;
                        return false;
                    }

                    text = string.Join(" ", args.GetRange(next, width).Select(a => a.Text));
                    next += width;
                }

                if (TryConvert(text, parameter.Type, out values[i], out var reason)) continue;
                problem = $"{parameter.Name}: {reason}";
                return false;
            }

            if (next >= args.Count) return true;
            wrongCount = true;
            return false;
        }

        private static int ParameterAt(Command command, List<Token> args, int done)
        {
            var used = 0;
            for (var i = 0; i < command.Parameters.Count; i++)
            {
                if (IsRest(command, i)) return i;
                var width = used < args.Count && args[used].Grouped ? 1 : Width(command.Parameters[i].Type);
                if (used + width > done) return i;
                used += width;
            }

            return -1;
        }

        private static bool IsRest(Command command, int index) =>
            index == command.Parameters.Count - 1 && command.Parameters[index].Type == typeof(string);

        private static bool IsWhole(Type type) =>
            type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) ||
            type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort) || type == typeof(sbyte);

        private static bool IsFraction(Type type) =>
            type == typeof(float) || type == typeof(double) || type == typeof(decimal);

        private static float[] Numbers(string text)
        {
            var parts = text.Trim('(', ')', '[', ']', ' ').Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            var numbers = new float[parts.Length];
            for (var i = 0; i < parts.Length; i++)
                if (!float.TryParse(parts[i], NumberStyles.Float, Invariant, out numbers[i]))
                    return null;
            return numbers;
        }

        private static object Vector(Type type, float[] n)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type == typeof(Vector2)) return new Vector2(n[0], n[1]);
            if (type == typeof(Vector2Int)) return Vector2Int.RoundToInt(new Vector2(n[0], n[1]));
            if (type == typeof(Vector3)) return new Vector3(n[0], n[1], n[2]);
            if (type == typeof(Vector3Int)) return Vector3Int.RoundToInt(new Vector3(n[0], n[1], n[2]));
            if (type == typeof(Quaternion)) return Quaternion.Euler(n[0], n[1], n[2]);
            return new Vector4(n[0], n[1], n[2], n[3]);
        }

        private static IEnumerable<Component> SceneObjects(Type type)
        {
            var console = CustomConsole.Instance != null ? CustomConsole.Instance.gameObject : null;
            return Object.FindObjectsByType(type, FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .OfType<Component>()
                .Where(c => c.gameObject != console);
        }

        private static GameObject FindObject(string name, Type component)
        {
            GameObject inactive = null;
            foreach (var transform in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID))
            {
                if (!transform.name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                if (component != null && transform.GetComponent(component) == null) continue;
                if (transform.gameObject.activeInHierarchy) return transform.gameObject;
                if (inactive == null) inactive = transform.gameObject;
            }

            return inactive;
        }

        private static string Number(double value) => value.ToString("0.###", Invariant);

        private static string JoinOr(IReadOnlyList<string> names) =>
            names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " or " + names[names.Count - 1];
    }
}
