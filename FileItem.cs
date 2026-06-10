using System;
using System.Collections.Generic;

namespace Widget_base1
{
    public class FileItem
    {
        public string FilePath    { get; set; } = "";
        public string Name        { get; set; } = "";
        public string Extension   { get; set; } = "";
        public DateTime CreatedTime { get; set; }
        public List<string> Tags  { get; set; } = new();
    }
}
