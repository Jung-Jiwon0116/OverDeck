using System;
using System.Collections.Generic;

namespace Widget_base1
{
    public class TagService
    {
        private static readonly HashSet<string> DocExts   = new() { ".pdf", ".doc", ".docx", ".ppt", ".pptx", ".xls", ".xlsx", ".hwp", ".txt" };
        private static readonly HashSet<string> ImgExts   = new() { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".ico" };
        private static readonly HashSet<string> VideoExts = new() { ".mp4", ".avi", ".mkv", ".mov", ".wmv", ".flv" };
        private static readonly HashSet<string> AudioExts = new() { ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a" };
        private static readonly HashSet<string> ZipExts   = new() { ".zip", ".rar", ".7z", ".tar", ".gz" };
        private static readonly HashSet<string> CodeExts  = new() { ".cs", ".py", ".js", ".ts", ".java", ".cpp", ".c", ".html", ".css", ".json" };

        public List<string> GenerateTags(FileItem file)
        {
            var tags = new List<string>();
            var ext  = file.Extension;
            var name = file.Name.ToLower();

            // 확장자 카테고리 태그
            if (DocExts.Contains(ext))        tags.Add("문서");
            else if (ImgExts.Contains(ext))   tags.Add("이미지");
            else if (VideoExts.Contains(ext)) tags.Add("동영상");
            else if (AudioExts.Contains(ext)) tags.Add("음악");
            else if (ZipExts.Contains(ext))   tags.Add("압축");
            else if (CodeExts.Contains(ext))  tags.Add("코드");
            else if (!string.IsNullOrEmpty(ext))
                tags.Add(ext.TrimStart('.'));

            // 이름 기반 태그
            if (name.Contains("report") || name.Contains("보고서")) tags.Add("report");
            if (name.Contains("lecture") || name.Contains("강의"))   tags.Add("lecture");
            if (name.Contains("invoice") || name.Contains("청구"))   tags.Add("invoice");
            if (name.Contains("img") || name.Contains("photo"))      tags.Add("image");

            // 날짜 기반
            if ((DateTime.Now - file.CreatedTime).TotalDays < 7)
                tags.Add("최근");

            return tags;
        }
    }
}
