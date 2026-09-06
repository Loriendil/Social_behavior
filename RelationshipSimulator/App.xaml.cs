using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace RelationshipSimulator;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        base.OnStartup(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        string? logPath = TryWriteCrashLog(e.Exception);

        string message = $"Необработанная ошибка: {e.Exception.Message}";
        if (logPath is not null)
        {
            message += $"\n\nПолная трассировка записана в файл: {logPath}";
        }

        MessageBox.Show(message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    /// <summary>
    /// Дописывает полную трассировку исключения в crash.log рядом с исполняемым файлом
    /// (для ошибки повторного входа стек и есть диагноз — одного текста сообщения
    /// недостаточно). Сбой записи не должен превращаться во второе необработанное
    /// исключение, поэтому ошибки логирования проглатываются, а метод возвращает null.
    /// Возвращает путь к файлу при успехе — диалог показывает, куда записана трассировка.
    /// </summary>
    internal static string? TryWriteCrashLog(Exception exception)
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "crash.log");
            File.AppendAllText(path,
                $"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} ==={Environment.NewLine}{exception}{Environment.NewLine}");
            return path;
        }
        catch
        {
            return null;
        }
    }
}
