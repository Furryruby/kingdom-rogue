using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Il2CppInterop.Runtime.Injection;

namespace KingdomRogue.Core
{
    [AttributeUsage(AttributeTargets.Class)]
    public class RegisterTypeInIl2Cpp : Attribute
    {
        public static void RegisterAssembly(Assembly asm)
        {
            IEnumerable<Type> types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null); }
            foreach (var type in types)
            {
                if (!type.IsClass || type.GetCustomAttribute<RegisterTypeInIl2Cpp>(false) == null)
                    continue;
                try
                {
                    ClassInjector.RegisterTypeInIl2Cpp(type);
                    RogueLog.Debug($"Registered: {type.FullName}");
                }
                catch (Exception ex)
                {
                    RogueLog.Error($"Register {type.FullName}: {ex.Message}");
                }
            }
        }
    }
}
