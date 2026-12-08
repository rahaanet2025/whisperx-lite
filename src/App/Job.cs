using System.ComponentModel;
using WhisperLite;
using System.Runtime.CompilerServices;

namespace WhisperLite.App
{
    // One file in the queue.
    public class Job : INotifyPropertyChanged
    {
        public string Path { get; }
        public string Name => System.IO.Path.GetFileName(Path);

        JobState state = JobState.Waiting;
        string detail = "";
        double progress;
        string output;
        bool stopped;

        public Job(string path) { Path = path; }

        public JobState State { get => state; set => Set(ref state, value); }
        public string Detail { get => detail; set => Set(ref detail, value); }
        public double Progress { get => progress; set => Set(ref progress, value); }
        public string Output { get => output; set => Set(ref output, value); }
        public bool Stopped { get => stopped; set => Set(ref stopped, value); }
        public bool Again;   // "Do again": ignore the skip-existing option for this file

        public event PropertyChangedEventHandler PropertyChanged;

        void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
