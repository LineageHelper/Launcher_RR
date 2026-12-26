using System.Globalization;
using System.IO;

namespace Launcher;

static class L
{
    public static readonly string[] Codes = { "ru", "uk", "en" };
    public static readonly string[] Names = { "Русский", "Українська", "English" };
    static readonly string FileName = Path.Combine(AppContext.BaseDirectory, "lang.txt");
    public static int Index { get; private set; } = Load();

    static int Load()
    {
        var code = File.Exists(FileName) ? File.ReadAllText(FileName).Trim() : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var i = Array.IndexOf(Codes, code);
        return i < 0 ? 2 : i;
    }

    public static void Set(int i)
    {
        Index = i;
        try { File.WriteAllText(FileName, Codes[i]); } catch { }
    }

    public static string T(string key) => Text[key][Index];

    // порядок: русский, украинский, английский
    static readonly Dictionary<string, string[]> Text = new()
    {
        ["menu"] = new[] { "МЕНЮ", "МЕНЮ", "MENU" },
        ["open"] = new[] { "Открыть", "Відкрити", "Open" },
        ["exit"] = new[] { "Выход", "Вихід", "Exit" },
        ["check"] = new[] { "Проверить обновления", "Перевірити оновлення", "Check for updates" },
        ["autostart"] = new[] { "Запускать вместе с Windows", "Запускати разом з Windows", "Start with Windows" },
        ["folder"] = new[] { "Открыть папку программ", "Відкрити теку програм", "Open programs folder" },
        ["github"] = new[] { "Открыть GitHub", "Відкрити GitHub", "Open GitHub" },
        ["checking"] = new[] { "Проверка обновлений…", "Перевірка оновлень…", "Checking for updates…" },
        ["noRepo"] = new[] { "Соберите лаунчер через GitHub Actions", "Зберіть лаунчер через GitHub Actions", "Build the launcher with GitHub Actions" },
        ["selfUpdate"] = new[] { "Обновление лаунчера", "Оновлення лаунчера", "Launcher update" },
        ["updates"] = new[] { "Есть обновления", "Є оновлення", "Updates available" },
        ["failed"] = new[] { "Не удалось проверить программ", "Не вдалося перевірити програм", "Programs not checked" },
        ["upToDate"] = new[] { "Всё актуально", "Усе актуально", "Everything is up to date" },
        ["error"] = new[] { "Ошибка", "Помилка", "Error" },
        ["close"] = new[] { "Закройте и повторите", "Закрийте та повторіть", "Close it and try again" },
        ["noStart"] = new[] { "Не запустилось", "Не запустилося", "Could not start" },
        ["noRelease"] = new[] { "Нет релиза или сети", "Немає релізу або мережі", "No release or no network" },
        ["loading"] = new[] { "Загрузка обновления", "Завантаження оновлення", "Downloading update" },
        ["wait"] = new[] { "Пожалуйста, подождите чуть-чуть.", "Будь ласка, трохи зачекайте.", "Please wait a moment." },
        ["noAsset"] = new[] { "В релизе нет файла", "У релізі немає файлу", "Missing file in release" },
        ["partial"] = new[] { "Файл скачан не полностью", "Файл завантажено не повністю", "Download is incomplete" },
    };
}
