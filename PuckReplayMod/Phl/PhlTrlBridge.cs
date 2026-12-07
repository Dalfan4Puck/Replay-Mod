using System;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace PuckReplayMod
{
    /// <summary>
    /// Reflection bridge to Toaster's Reskin Loader (same approach as PhlSync).
    /// No compile-time dependency on ToasterReskinLoader.dll.
    /// </summary>
    internal static class PhlTrlBridge
    {
        private const string AssemblyName = "ToasterReskinLoader";
        private const BindingFlags StaticFlags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        private static Assembly assembly;
        private static Type pathManagerType;
        private static Type reskinRegistryType;
        private static Type presetType;
        private static Type presetApplierType;
        private static Type reskinProfileManagerType;
        private static Type jerseySwapperType;
        private static MethodInfo setJerseyForPlayerMethod;
        private static MethodInfo clearJerseyCacheMethod;

        public static bool Available
        {
            get
            {
                try
                {
                    return Asm != null &&
                        PathManagerType != null &&
                        PresetType != null &&
                        PresetApplierType != null &&
                        !string.IsNullOrEmpty(GameRootFolder);
                }
                catch
                {
                    return false;
                }
            }
        }

        public static string GameRootFolder
        {
            get { return GetStaticProp(PathManagerType, "GameRootFolder") as string; }
        }

        public static string LocalReskinFolder
        {
            get { return GetStaticProp(PathManagerType, "LocalReskinFolder") as string; }
        }

        public static void ReloadPacks()
        {
            InvokeStatic(ReskinRegistryType, "ReloadPacks");
        }

        public static void LoadProfile()
        {
            InvokeStatic(ReskinProfileManagerType, "LoadProfile");
        }

        public static object BuildPreset(string presetName, JObject fields)
        {
            object preset = Activator.CreateInstance(PresetType);
            SetMember(PresetType, preset, "PresetName", presetName);
            SetMember(PresetType, preset, "Fields", fields);
            return preset;
        }

        public static void ApplyPreset(object preset)
        {
            MethodInfo method = PresetApplierType.GetMethod("Apply", StaticFlags);
            if (method == null)
            {
                throw new MissingMethodException("PresetApplier.Apply");
            }

            ParameterInfo[] parameters = method.GetParameters();
            object[] args;
            if (parameters.Length == 1)
            {
                args = new object[] { preset };
            }
            else
            {
                object teamDefault = ParseEnumOrDefault(parameters[1].ParameterType, "None");
                args = new object[] { preset, teamDefault };
            }

            method.Invoke(null, args);
        }

        public static void RefreshWorld()
        {
            InvokeStatic(PresetApplierType, "RefreshWorld");
        }

        /// <summary>
        /// TRL's RefreshWorld only walks live GetPlayersByTeam lists, which omit replay clones.
        /// Re-apply jersey textures directly onto replay players after profile changes.
        /// </summary>
        public static int ApplyJerseysToReplayPlayers()
        {
            MethodInfo setJersey = EnsureSetJerseyMethod();
            if (setJersey == null)
            {
                return 0;
            }

            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            if (playerManager == null)
            {
                return 0;
            }

            MethodInfo clearCache = EnsureClearJerseyCacheMethod();
            if (clearCache != null)
            {
                try
                {
                    clearCache.Invoke(null, null);
                }
                catch
                {
                }
            }

            int applied = 0;
            foreach (Player player in PlayerRegistry.GetReplayPlayers())
            {
                if (player == null)
                {
                    continue;
                }

                try
                {
                    setJersey.Invoke(null, new object[] { player });
                    applied++;
                }
                catch
                {
                }
            }

            return applied;
        }

        private static MethodInfo EnsureSetJerseyMethod()
        {
            if (setJerseyForPlayerMethod != null)
            {
                return setJerseyForPlayerMethod;
            }

            Type type = EnsureJerseySwapperType();
            if (type == null)
            {
                return null;
            }

            setJerseyForPlayerMethod = type.GetMethod("SetJerseyForPlayer", StaticFlags);
            return setJerseyForPlayerMethod;
        }

        private static MethodInfo EnsureClearJerseyCacheMethod()
        {
            if (clearJerseyCacheMethod != null)
            {
                return clearJerseyCacheMethod;
            }

            Type type = EnsureJerseySwapperType();
            if (type == null)
            {
                return null;
            }

            clearJerseyCacheMethod = type.GetMethod("ClearJerseyCache", StaticFlags);
            return clearJerseyCacheMethod;
        }

        private static Type EnsureJerseySwapperType()
        {
            if (jerseySwapperType != null)
            {
                return jerseySwapperType;
            }

            if (Asm == null)
            {
                return null;
            }

            jerseySwapperType = Asm.GetType("ToasterReskinLoader.swappers.JerseySwapper");
            return jerseySwapperType;
        }

        private static Assembly Asm
        {
            get
            {
                if (assembly != null)
                {
                    return assembly;
                }

                foreach (Assembly candidate in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (string.Equals(candidate.GetName().Name, AssemblyName, StringComparison.Ordinal))
                    {
                        assembly = candidate;
                        break;
                    }
                }

                return assembly;
            }
        }

        private static Type PathManagerType
        {
            get
            {
                if (pathManagerType == null)
                {
                    pathManagerType = Asm != null ? Asm.GetType("ToasterReskinLoader.PathManager") : null;
                }

                return pathManagerType;
            }
        }

        private static Type ReskinRegistryType
        {
            get
            {
                if (reskinRegistryType == null)
                {
                    reskinRegistryType = Asm != null ? Asm.GetType("ToasterReskinLoader.ReskinRegistry") : null;
                }

                return reskinRegistryType;
            }
        }

        private static Type PresetType
        {
            get
            {
                if (presetType == null)
                {
                    presetType = Asm != null ? Asm.GetType("ToasterReskinLoader.presets.Preset") : null;
                }

                return presetType;
            }
        }

        private static Type PresetApplierType
        {
            get
            {
                if (presetApplierType == null)
                {
                    presetApplierType = Asm != null ? Asm.GetType("ToasterReskinLoader.presets.PresetApplier") : null;
                }

                return presetApplierType;
            }
        }

        private static Type ReskinProfileManagerType
        {
            get
            {
                if (reskinProfileManagerType == null)
                {
                    reskinProfileManagerType = Asm != null
                        ? Asm.GetType("ToasterReskinLoader.ReskinProfileManager")
                        : null;
                }

                return reskinProfileManagerType;
            }
        }

        private static object GetStaticProp(Type type, string name)
        {
            PropertyInfo property = type != null ? type.GetProperty(name, StaticFlags) : null;
            return property != null ? property.GetValue(null, null) : null;
        }

        private static void SetMember(Type type, object instance, string name, object value)
        {
            PropertyInfo property = type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (property != null && property.CanWrite)
            {
                property.SetValue(instance, value, null);
                return;
            }

            FieldInfo field = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field != null)
            {
                field.SetValue(instance, value);
                return;
            }

            throw new MissingMemberException(type.FullName, name);
        }

        private static object InvokeStatic(Type type, string name, params object[] args)
        {
            Type[] argTypes = args.Select(arg => arg != null ? arg.GetType() : typeof(object)).ToArray();
            MethodInfo method = type != null
                ? type.GetMethod(name, StaticFlags, null, argTypes, null) ?? type.GetMethod(name, StaticFlags)
                : null;
            if (method == null)
            {
                throw new MissingMethodException(type != null ? type.FullName : "(null)", name);
            }

            return method.Invoke(null, args);
        }

        private static object ParseEnumOrDefault(Type enumType, string name)
        {
            try
            {
                return Enum.Parse(enumType, name);
            }
            catch
            {
                return Activator.CreateInstance(enumType);
            }
        }
    }
}
