using System;
using System.Linq;
using System.Reflection;
using ScreenRecorderLib;

internal static class Program
{
    private static void Main()
    {
        Assembly assembly = typeof(Recorder).Assembly;

        Type[] allTypes = assembly
            .GetExportedTypes()
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToArray();

        Console.WriteLine("ALL PUBLIC TYPES:");

        foreach (Type type in allTypes)
        {
            Console.WriteLine(type.FullName ?? type.Name);
        }

        Console.WriteLine();
        Console.WriteLine("DETAILS:");

        foreach (Type type in allTypes)
        {
            string fullName = type.FullName ?? type.Name;

            if (!IsInteresting(fullName))
            {
                continue;
            }

            PrintType(type);
        }

        Console.WriteLine();
        Console.WriteLine("DONE");
    }

    private static bool IsInteresting(string name)
    {
        string[] words =
        {
            "Recorder",
            "Recording",
            "Output",
            "Audio",
            "Video",
            "Overlay",
            "Mouse",
            "Source",
            "Webcam",
            "Display",
            "Monitor",
            "H264"
        };

        return words.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    private static void PrintType(Type type)
    {
        Console.WriteLine();
        Console.WriteLine("--- TYPE: " + (type.FullName ?? type.Name) + " ---");

        if (type.BaseType is not null && type.BaseType != typeof(object))
        {
            Console.WriteLine("  BASE: " + FormatType(type.BaseType));
        }

        if (type.IsEnum)
        {
            foreach (string name in Enum.GetNames(type))
            {
                object value = Enum.Parse(type, name);
                Console.WriteLine("  VALUE: " + name + " = " + Convert.ToInt64(value));
            }

            return;
        }

        foreach (ConstructorInfo constructor in type.GetConstructors(
            BindingFlags.Public |
            BindingFlags.Instance |
            BindingFlags.DeclaredOnly))
        {
            string parameters = string.Join(", ", constructor.GetParameters().Select(p =>
                FormatType(p.ParameterType) + " " + p.Name));

            Console.WriteLine("  CTOR: (" + parameters + ")");
        }

        foreach (FieldInfo field in type.GetFields(
            BindingFlags.Public |
            BindingFlags.Instance |
            BindingFlags.Static |
            BindingFlags.DeclaredOnly))
        {
            string modifiers = field.IsStatic ? "static " : string.Empty;
            Console.WriteLine("  FIELD: " + modifiers + FormatType(field.FieldType) + " " + field.Name);
        }

        foreach (PropertyInfo property in type.GetProperties(
            BindingFlags.Public |
            BindingFlags.Instance |
            BindingFlags.Static |
            BindingFlags.DeclaredOnly))
        {
            string modifiers = property.GetMethod?.IsStatic == true ? "static " : string.Empty;
            Console.WriteLine("  PROP: " + modifiers + FormatType(property.PropertyType) + " " + property.Name);
        }

        foreach (EventInfo eventInfo in type.GetEvents(
            BindingFlags.Public |
            BindingFlags.Instance |
            BindingFlags.Static |
            BindingFlags.DeclaredOnly))
        {
            Console.WriteLine("  EVENT: " + FormatType(eventInfo.EventHandlerType) + " " + eventInfo.Name);
        }

        foreach (MethodInfo method in type.GetMethods(
            BindingFlags.Public |
            BindingFlags.Instance |
            BindingFlags.Static |
            BindingFlags.DeclaredOnly))
        {
            if (method.IsSpecialName)
            {
                continue;
            }

            string modifiers = method.IsStatic ? "static " : string.Empty;
            string parameters = string.Join(", ", method.GetParameters().Select(p =>
                FormatType(p.ParameterType) + " " + p.Name));

            Console.WriteLine(
                "  METHOD: " +
                modifiers +
                FormatType(method.ReturnType) +
                " " +
                method.Name +
                "(" +
                parameters +
                ")");
        }
    }

    private static string FormatType(Type type)
    {
        Type? elementType = type.GetElementType();

        if (elementType is not null)
        {
            if (type.IsArray)
            {
                return FormatType(elementType) + "[]";
            }

            return FormatType(elementType);
        }

        if (type.IsGenericType)
        {
            string name = type.Name;
            int backtickIndex = name.IndexOf('`');

            if (backtickIndex >= 0)
            {
                name = name.Substring(0, backtickIndex);
            }

            string arguments = string.Join(", ", type.GetGenericArguments().Select(FormatType));
            return name + "<" + arguments + ">";
        }

        return type.Name;
    }
}
