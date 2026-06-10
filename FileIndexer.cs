using System;
using System.Collections.Generic;
using System.IO;

namespace Widget_base1
{
    public class FileIndexer
    {
        public List<FileItem> Scan(string folderPath)
        {
            var result = new List<FileItem>();
            if (!Directory.Exists(folderPath)) return result;

            try
            {
                foreach (var file in Directory.EnumerateFiles(folderPath, "*.*", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        var info = new FileInfo(file);
                        result.Add(new FileItem
                        {
                            FilePath    = info.FullName,
                            Name        = info.Name,
                            Extension   = info.Extension.ToLower(),
                            CreatedTime = info.CreationTime
                        });
                    }
                    catch { }
                }
            }
            catch { }

            return result;
        }
    }
}
