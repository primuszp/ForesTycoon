using System;
using System.IO;
using ForesTycoon.Rules;

namespace ForesTycoon
{
    internal static class SaveGameFile
    {
        internal static void Write(string path, Action<Stream> save)
        {
            ArgumentNullException.ThrowIfNull(save);
            RuleProject.WriteAtomic(path, temporary => {
                using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                save(stream);
            }, overwrite: true);
        }
    }
}
