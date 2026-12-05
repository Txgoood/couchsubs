// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;

namespace CouchSubs.Core.Dubbing;

public static class SpeakerProfileRecovery
{
    /// <summary>Only invalid data is quarantined. I/O and permission errors must block writes.</summary>
    public static T? Load<T>(string path, Func<string, T> read, Action<string> report) where T : class
    {
        return Read(path) ?? Read(path + ".previous");

        T? Read(string candidate)
        {
            try
            {
                _ = File.GetAttributes(candidate);
                var value = read(candidate);
                if (candidate != path) report("recovered_previous");
                return value;
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (Exception error) when (error is JsonException or InvalidDataException)
            {
                File.Move(candidate, candidate + ".invalid." + Guid.NewGuid().ToString("N"));
                report("quarantined_invalid");
                return null;
            }
        }
    }

    public static void Commit(string temporary, string path, bool preservePrevious = true)
    {
        var backup = path + ".previous";
        if (!preservePrevious) File.Delete(backup);
        if (File.Exists(path)) File.Replace(temporary, path, preservePrevious ? backup : null);
        else File.Move(temporary, path);
    }
}
