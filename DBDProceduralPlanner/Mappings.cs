using System;
using System.Linq;
using System.Reflection;

using CUE4Parse.FileProvider;






namespace DBDProceduralPlanner
{
    /*
        * Loads a .usmap file into a file provider.
        * The reader is looked up by name, CUE4Parse has moved it between namespaces across its versions.
    */
    public static class Mappings
    {
        private const string readerName = "FileUsmapTypeMappingsProvider";


        public static void Load(DefaultFileProvider provider, string path)
        {
            Type readerType = typeof(DefaultFileProvider).Assembly.GetExportedTypes().FirstOrDefault(type => type.Name == readerName);
            if (readerType == null)
                throw new MissingMemberException(readerName);


            /* The constructor taking the path, any other parameters keep their defaults. */
            ConstructorInfo constructor = readerType.GetConstructors().FirstOrDefault(candidate =>
            {
                ParameterInfo[] parameters = candidate.GetParameters();
                return parameters.Length > 0 && parameters[0].ParameterType == typeof(string) && parameters.Skip(1).All(parameter => parameter.IsOptional);
            });

            if (constructor == null)
                throw new MissingMethodException(readerName, ".ctor(string)");

            object[] arguments = new object[constructor.GetParameters().Length];
            arguments[0] = path;
            for (int i = 1; i < arguments.Length; i++)
                arguments[i] = Type.Missing;

            object reader = constructor.Invoke(BindingFlags.OptionalParamBinding, null, arguments, null);


            PropertyInfo container = provider.GetType().GetProperty("MappingsContainer");
            if (container == null)
                throw new MissingMemberException(provider.GetType().Name, "MappingsContainer");

            container.SetValue(provider, reader);
        }
    }
}
