using System;
using System.IO;
using System.Text.Json;

namespace Widget_base1
{
    /// <summary>
    /// 마이크로 인터랙션 효과의 ON/OFF 설정을 관리한다.
    /// %AppData%\OverDeck\effect_settings.json 에 JSON으로 저장된다.
    /// </summary>
    public class EffectSettings
    {
        // ── 효과 ON/OFF 플래그 ──────────────────────────────────────
        public bool PressEffect     { get; set; } = true;   // ① 클릭 탄성 피드백
        public bool DesktopIconPush { get; set; } = false;  // ② 바탕화면 아이콘 밀기

        // ── 싱글턴 ──────────────────────────────────────────────────
        private static EffectSettings _instance;
        public static EffectSettings Instance => _instance ??= Load();

        // 외부에서 인스턴스를 강제 갱신할 때 (설정창 저장 후 반영)
        public static void Reload() => _instance = Load();

        // ── 저장 경로 ────────────────────────────────────────────────
        private static string FilePath =>
            WidgetStorage.GetAppDataPath("effect_settings.json");

        // ── Load / Save ──────────────────────────────────────────────

        public static EffectSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var loaded = JsonSerializer.Deserialize<EffectSettings>(
                        File.ReadAllText(FilePath));
                    if (loaded != null) return loaded;
                }
            }
            catch { }
            return new EffectSettings();
        }

        public void Save()
        {
            try
            {
                File.WriteAllText(FilePath,
                    JsonSerializer.Serialize(this,
                        new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }
    }
}
