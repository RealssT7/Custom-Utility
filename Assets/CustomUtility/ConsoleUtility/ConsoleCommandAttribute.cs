using System;

namespace CustomUtility.ConsoleUtility.Attributes
{
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = true)]
    public class ConsoleCommandAttribute : Attribute
    {
        public string CommandName { get; }

        public string CommandDescription { get; }

        public ConsoleCommandAttribute(string command = null, string commandDescription = "")
        {
            CommandName = command;
            CommandDescription = commandDescription;
        }
    }
}
