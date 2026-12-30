using System.IO;
using System.Linq;
using UnityEngine;

namespace CCStudios.CCLicenses
{
    public static class ProgramFile
    {
        /// <summary>
        /// SHA-256 of the file with the code of your game: Assembly-CSharp.dll with Mono, or GameAssembly with IL2CPP.
        /// It is empty in the editor and on phones, where the store already signs the game.
        /// If your code is in other assemblies (asmdef), put the name of the most important one here.
        /// </summary>
        public static string Hash()
        {
            var folder = Path.GetDirectoryName(Application.dataPath) ?? "";
            var file = new[]
            {
                Path.Combine(Application.dataPath, "Managed", "Assembly-CSharp.dll"),
                Path.Combine(Application.dataPath, "Resources", "Data", "Managed", "Assembly-CSharp.dll"), // macOS
                Path.Combine(folder, "GameAssembly.dll"),
                Path.Combine(folder, "GameAssembly.so"),
                Path.Combine(Application.dataPath, "Frameworks", "GameAssembly.dylib"), // macOS
            }.FirstOrDefault(File.Exists);
            return file == null ? "" : CCLicensesClient.Sha256(File.ReadAllBytes(file));
        }
    }
}
