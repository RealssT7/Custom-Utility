using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace CustomUtility.ConsoleUtility
{
    public sealed class CommandParameter
    {
        public string Name { get; }
        public Type Type { get; }
        public bool Optional { get; }
        public object Default { get; }

        internal CommandParameter(string name, Type type, bool optional = false, object defaultValue = null)
        {
            Name = name;
            Type = type;
            Optional = optional;
            Default = defaultValue;
        }

        internal static CommandParameter From(ParameterInfo info) =>
            new(info.Name, info.ParameterType, info.HasDefaultValue, info.HasDefaultValue ? info.DefaultValue : null);
    }

    public sealed class Command
    {
        private readonly CommandParameter[] _parameters;
        private readonly Func<object, object[], object> _run;

        public string Name { get; }
        public string Description { get; }
        public Type DeclaringType { get; }
        public bool NeedsTarget { get; }
        public IReadOnlyList<CommandParameter> Parameters => _parameters;

        public string Usage =>
            Name + string.Concat(_parameters.Select(p => p.Optional ? $" [{p.Name}]" : $" <{p.Name}>"));

        internal Command(string name, string description, Type declaringType, bool needsTarget,
            CommandParameter[] parameters, Func<object, object[], object> run)
        {
            Name = name;
            Description = description ?? "";
            DeclaringType = declaringType;
            NeedsTarget = needsTarget;
            _parameters = parameters;
            _run = run;
        }

        public object Run(object target, object[] values) => _run(target, values);
    }
}
