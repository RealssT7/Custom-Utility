using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using CustomUtility.ConsoleUtility.Attributes;
using UnityEngine;

namespace CustomUtility.ConsoleUtility
{
    public sealed class CommandMatch
    {
        public IReadOnlyList<Command> Overloads { get; }
        public IReadOnlyList<int> Hits { get; }
        public string Name => Overloads[0].Name;
        internal int Score { get; }

        internal CommandMatch(IReadOnlyList<Command> overloads, IReadOnlyList<int> hits, int score)
        {
            Overloads = overloads;
            Hits = hits;
            Score = score;
        }
    }

    public static class CommandRegistry
    {
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                                             BindingFlags.Instance | BindingFlags.DeclaredOnly;

        private static readonly List<Command> Found = new();
        private static readonly List<Command> Added = new();
        private static readonly Dictionary<string, List<Command>> ByName = new(StringComparer.OrdinalIgnoreCase);
        private static bool _scanned;
        private static Task<List<Command>> _scan;

        public static IEnumerable<IReadOnlyList<Command>> Groups
        {
            get
            {
                Load();
                return ByName.Values.OrderBy(list => list[0].Name, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        public static bool TryGet(string name, out IReadOnlyList<Command> overloads)
        {
            Load();
            overloads = null;
            if (name == null || !ByName.TryGetValue(name, out var list)) return false;
            overloads = list;
            return true;
        }

        public static Command Register(string name, string description, Delegate method)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A command needs a name", nameof(name));
            if (method == null) throw new ArgumentNullException(nameof(method));

            Load();
            var info = method.Method;
            var target = method.Target;
            var command = new Command(Clean(name), description, info.DeclaringType, false,
                info.GetParameters().Select(CommandParameter.From).ToArray(), (_, values) => info.Invoke(target, values));

            var unsupported = command.Parameters.FirstOrDefault(p => !CommandParser.Supports(p.Type));
            if (unsupported != null)
                throw new ArgumentException($"{unsupported.Type.Name} values are not supported ({unsupported.Name})");

            Added.Add(command);
            Index();
            return command;
        }

        public static bool Unregister(string name)
        {
            Load();
            var removed = Found.RemoveAll(c => Same(c.Name, name)) + Added.RemoveAll(c => Same(c.Name, name));
            Index();
            return removed > 0;
        }

        public static void Refresh()
        {
            _scanned = false;
            _scan = null;
            Load();
        }

        public static string DescriptionOf(IEnumerable<Command> overloads) =>
            overloads.Select(c => c.Description).FirstOrDefault(d => !string.IsNullOrEmpty(d)) ?? "";

        public static List<CommandMatch> Find(string typed, int max)
        {
            Load();
            var matches = new List<CommandMatch>();
            if (string.IsNullOrEmpty(typed)) return matches;

            foreach (var overloads in ByName.Values)
            {
                var score = Score(overloads[0].Name, typed, out var hits);
                if (score >= 0) matches.Add(new CommandMatch(overloads, hits, score));
            }

            return matches
                .OrderBy(m => m.Score)
                .ThenBy(m => m.Name.Length)
                .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                .Take(max)
                .ToList();
        }

        public static string Closest(string typed)
        {
            Load();
            if (string.IsNullOrEmpty(typed)) return null;

            string best = null;
            var bestDistance = int.MaxValue;
            foreach (var overloads in ByName.Values)
            {
                var name = overloads[0].Name;
                var distance = Distance(typed.ToLowerInvariant(), name.ToLowerInvariant());
                if (distance >= bestDistance) continue;
                best = name;
                bestDistance = distance;
            }

            return bestDistance <= Mathf.Max(2, typed.Length / 3) ? best : null;
        }

        public static string UsageOf(IReadOnlyList<Command> overloads)
        {
            var longest = overloads.OrderByDescending(c => c.Parameters.Count).First();
            var required = overloads.Min(c => c.Parameters.Count(p => !p.Optional));
            var usage = new StringBuilder(longest.Name);
            for (var i = 0; i < longest.Parameters.Count; i++)
            {
                var parameter = longest.Parameters[i];
                var optional = parameter.Optional || i >= required;
                usage.Append(optional ? $" [{parameter.Name}]" : $" <{parameter.Name}>");
            }

            return usage.ToString();
        }

        internal static string SnakeCase(string name)
        {
            name = name.TrimStart('_');
            if (name.StartsWith("m_")) name = name.Substring(2);

            var text = new StringBuilder();
            for (var i = 0; i < name.Length; i++)
            {
                var c = name[i];
                if (char.IsUpper(c) && i > 0)
                {
                    var previous = name[i - 1];
                    var next = i + 1 < name.Length ? name[i + 1] : '\0';
                    if (char.IsLower(previous) || char.IsDigit(previous) || char.IsUpper(previous) && char.IsLower(next))
                        text.Append('_');
                }

                text.Append(char.ToLowerInvariant(c));
            }

            return text.ToString();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Added.Clear();
            _scanned = false;
            _scan = null;
        }

        internal static void Prewarm()
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            if (!_scanned && _scan == null) _scan = Task.Run(Scan);
#endif
        }

        internal static void Load()
        {
            if (_scanned) return;
            _scanned = true;
            var scan = _scan;
            _scan = null;

            List<Command> found;
            try
            {
                found = scan != null ? scan.Result : Scan();
            }
            catch (AggregateException)
            {
                found = Scan();
            }

            Found.Clear();
            Found.AddRange(found);
            Index();
        }

        private static List<Command> Scan()
        {
            var found = new List<Command>();
            var home = typeof(ConsoleCommandAttribute).Assembly;
            var homeName = home.GetName().Name;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic) continue;
                if (assembly != home && assembly.GetReferencedAssemblies().All(a => a.Name != homeName)) continue;

                foreach (var type in TypesOf(assembly))
                foreach (var member in type.GetMembers(Members))
                foreach (var attribute in member.GetCustomAttributes<ConsoleCommandAttribute>(false))
                    Collect(found, type, member, attribute);
            }

            return found;
        }

        private static void Collect(List<Command> found, Type type, MemberInfo member, ConsoleCommandAttribute attribute)
        {
            var name = Clean(string.IsNullOrWhiteSpace(attribute.CommandName) ? SnakeCase(member.Name) : attribute.CommandName);
            var description = attribute.CommandDescription;
            var isStatic = member switch
            {
                MethodInfo method => method.IsStatic,
                PropertyInfo property => (property.GetMethod ?? property.SetMethod).IsStatic,
                FieldInfo field => field.IsStatic,
                _ => true
            };

            if (!isStatic && !typeof(Component).IsAssignableFrom(type))
            {
                Debug.LogWarning($"Console command '{name}' skipped: {type.Name} is not a component, so the member has to be static.");
                return;
            }

            switch (member)
            {
                case MethodInfo method when method.ContainsGenericParameters:
                    Debug.LogWarning($"Console command '{name}' skipped: generic methods can't be commands.");
                    break;
                case MethodInfo method when ExtendsComponent(method, out var target):
                    Add(found, new Command(name, description, target, true,
                        method.GetParameters().Skip(1).Select(CommandParameter.From).ToArray(),
                        (t, v) => method.Invoke(null, new[] { t }.Concat(v).ToArray())));
                    break;
                case MethodInfo method:
                    Add(found, new Command(name, description, type, !isStatic,
                        method.GetParameters().Select(CommandParameter.From).ToArray(), (t, v) => method.Invoke(t, v)));
                    break;
                case PropertyInfo property when property.GetIndexParameters().Length == 0:
                    if (property.GetMethod != null)
                        Add(found, new Command(name, description, type, !isStatic, new CommandParameter[0], (t, _) => property.GetValue(t)));
                    if (property.SetMethod != null)
                        Add(found, new Command(name, description, type, !isStatic,
                            new[] { new CommandParameter("value", property.PropertyType) },
                            (t, v) =>
                            {
                                property.SetValue(t, v[0]);
                                return property.GetMethod != null ? property.GetValue(t) : null;
                            }));
                    break;
                case FieldInfo field:
                    Add(found, new Command(name, description, type, !isStatic, new CommandParameter[0], (t, _) => field.GetValue(t)));
                    if (!field.IsInitOnly && !field.IsLiteral)
                        Add(found, new Command(name, description, type, !isStatic,
                            new[] { new CommandParameter("value", field.FieldType) },
                            (t, v) =>
                            {
                                field.SetValue(t, v[0]);
                                return field.GetValue(t);
                            }));
                    break;
            }
        }

        private static bool ExtendsComponent(MethodInfo method, out Type target)
        {
            var parameters = method.GetParameters();
            target = parameters.Length > 0 ? parameters[0].ParameterType : null;
            return method.IsStatic && target != null && typeof(Component).IsAssignableFrom(target) &&
                   method.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false);
        }

        private static void Add(List<Command> found, Command command)
        {
            var unsupported = command.Parameters.FirstOrDefault(p => !CommandParser.Supports(p.Type));
            if (unsupported != null)
            {
                Debug.LogWarning($"Console command '{command.Name}' skipped: {unsupported.Type.Name} values are not supported ({unsupported.Name}).");
                return;
            }

            found.Add(command);
        }

        private static void Index()
        {
            ByName.Clear();
            foreach (var command in Found.Concat(Added))
            {
                if (!ByName.TryGetValue(command.Name, out var list)) ByName[command.Name] = list = new List<Command>();
                list.Add(command);
            }

            foreach (var key in ByName.Keys.ToList())
                ByName[key] = ByName[key].OrderBy(c => c.Parameters.Count).ToList();
        }

        private static int Score(string name, string typed, out List<int> hits)
        {
            hits = new List<int>();
            if (name.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
            {
                hits.AddRange(Enumerable.Range(0, typed.Length));
                return 0;
            }

            var at = name.IndexOf("_" + typed, StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                hits.AddRange(Enumerable.Range(at + 1, typed.Length));
                return 1;
            }

            at = name.IndexOf(typed, StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                hits.AddRange(Enumerable.Range(at, typed.Length));
                return 2;
            }

            if (typed.Length < 2) return -1;
            var from = 0;
            foreach (var c in typed)
            {
                var found = -1;
                for (var i = from; i < name.Length; i++)
                {
                    if (char.ToLowerInvariant(name[i]) != char.ToLowerInvariant(c)) continue;
                    found = i;
                    break;
                }

                if (found < 0)
                {
                    hits.Clear();
                    return -1;
                }

                hits.Add(found);
                from = found + 1;
            }

            return 3;
        }

        private static int Distance(string a, string b)
        {
            var previous = new int[b.Length + 1];
            var current = new int[b.Length + 1];
            for (var j = 0; j <= b.Length; j++) previous[j] = j;

            for (var i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                for (var j = 1; j <= b.Length; j++)
                {
                    var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                }

                (previous, current) = (current, previous);
            }

            return previous[b.Length];
        }

        private static string Clean(string name) => string.Join("_", name.Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries));

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static IEnumerable<Type> TypesOf(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                return e.Types.Where(type => type != null);
            }
        }
    }
}
