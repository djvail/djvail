using System.Collections.Generic;
using NAudio.CoreAudioApi;

namespace VailITVoice.Audio
{
    public sealed class AudioDeviceInfo
    {
        public string? Id { get; set; }
        public string Name { get; set; } = "";
        public override string ToString() => Name;
    }

    public static class AudioDevices
    {
        public static List<AudioDeviceInfo> Microphones() => List(DataFlow.Capture, "Windows default microphone");
        public static List<AudioDeviceInfo> Outputs() => List(DataFlow.Render, "Windows default speakers / headset");

        static List<AudioDeviceInfo> List(DataFlow flow, string defaultName)
        {
            var list = new List<AudioDeviceInfo> { new AudioDeviceInfo { Id = null, Name = defaultName } };
            try
            {
                using var en = new MMDeviceEnumerator();
                foreach (var d in en.EnumerateAudioEndPoints(flow, DeviceState.Active))
                    list.Add(new AudioDeviceInfo { Id = d.ID, Name = d.FriendlyName });
            }
            catch { /* no audio subsystem */ }
            return list;
        }

        public static MMDevice Get(DataFlow flow, string? id)
        {
            var en = new MMDeviceEnumerator();
            if (!string.IsNullOrEmpty(id))
            {
                try { return en.GetDevice(id); } catch { /* unplugged -> default */ }
            }
            return en.GetDefaultAudioEndpoint(flow, flow == DataFlow.Capture ? Role.Communications : Role.Multimedia);
        }
    }
}
