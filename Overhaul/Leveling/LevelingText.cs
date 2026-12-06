using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace Overhaul.Leveling
{
    internal static class LevelingText
    {
        private static readonly Dictionary<string,Dictionary<string,string>> Languages=new Dictionary<string,Dictionary<string,string>>();
        // Languages shipped in Localisation (translations<code>.json).
        static readonly string[] Shipped={"EN","FR","DE","ES","RU","ZH","JA","KO"};
        internal static string Get(string key)
        {
            string lang=Auga.TranslationLanguage.Current??(Auga.TranslationLanguage.Current=Auga.TranslationLanguage.GetCode(PlatformPrefs.GetString("language","English")));
            if(System.Array.IndexOf(Shipped,lang)<0)lang="EN";
            return Get(key,lang);
        }
        internal static string Get(string key,string language)
        {
            if(!Languages.TryGetValue(language,out var words))
            {
                string file="translations"+language+".json";
                string path=Path.Combine(LevelingConfig.DirectoryPath,"Localisation",file);
                words=JsonConvert.DeserializeObject<Dictionary<string,string>>(Utility.ConfigSections.Defaults(file));
                if(File.Exists(path))foreach(var entry in JsonConvert.DeserializeObject<Dictionary<string,string>>(File.ReadAllText(path)))words[entry.Key]=entry.Value;
                Languages[language]=words;
            }
            return words.TryGetValue(key,out string value)?value:language=="EN"?key:Get(key,"EN");
        }
    }
}
