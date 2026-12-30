using SimpleZip.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace SimpleZip
{
    public partial class ProgressWindow : Window
    {
        private SevenZipJob _job;
        private readonly List<string> _steps;
        private readonly long _totalBytes;
        private readonly string _cleanupTemp;
        private readonly string _openFolder;
        private readonly string _title;
        private readonly string _subtitle;
        private readonly string _idleSubtitle;
        private readonly DispatcherTimer _timer;
        private readonly Stopwatch _clock = new Stopwatch();
        private TimeSpan _lastSample;
        private long _lastBytes;
        private double _speed;
        private int _percent;
        private bool _finished;
        private bool _closed;
        private bool _closingByUser;
        private bool _paused;
        private readonly bool _autoStart;
        private readonly string _workingDirectory;

        public JobResult Result { get; private set; }

        public ProgressWindow(string title, string subtitle, List<string> steps, long totalBytes, string cleanupTemp, string openFolder, bool autoStart = true, string workingDirectory = null)
        {
            InitializeComponent();
            _title = title ?? "正在处理";
            _subtitle = subtitle ?? "正在处理...";
            _idleSubtitle = _subtitle;
            _steps = steps ?? new List<string>();
            _totalBytes = totalBytes;
            _cleanupTemp = cleanupTemp;
            _openFolder = openFolder;
            _autoStart = autoStart;
            _workingDirectory = workingDirectory;

            WindowTitleText.Text = _title + " - 简单压缩";
            HeadTitleText.Text = _title;
            HeadSubText.Text = _subtitle;
            BytesTotalRun.Text = FormatBytes(_totalBytes);
            BytesDoneRun.Text = "0 B";
            PercentText.Text = "0%";

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _timer.Tick += Timer_Tick;
            Loaded += ProgressWindow_Loaded;
            Closing += ProgressWindow_Closing;
            Closed += (s, e) => _closed = true;
            WindowGlass.Attach(this, RootBorder, 10);
        }

        private void ProgressWindow_Loaded(object sender, RoutedEventArgs e)
        {
            WindowActivation.Attach(this);
            if (!_autoStart) return;
            StartJob();
        }

        public void StartJob()
        {
            if (_job != null) return;
            _clock.Start();
            _lastSample = _clock.Elapsed;
            _job = new SevenZipJob(_steps, _totalBytes, _cleanupTemp, null, _workingDirectory);
            _job.ProgressChanged += (pct, file) =>
            {
                Dispatcher.BeginInvoke(new Action(() => OnProgress(pct, file)));
            };
            _job.Completed += res =>
            {
                Dispatcher.BeginInvoke(new Action(() => OnCompleted(res)));
            };
            _job.Start();
            _timer.Start();
        }

        private void OnProgress(int pct, string file)
        {
            if (_finished) return;
            if (pct < _percent) return;
            _percent = Math.Max(0, Math.Min(100, pct));
            MainProgressBar.Value = _percent;
            PercentText.Text = _percent + "%";
            if (_totalBytes > 0)
            {
                long done = (long)(_totalBytes * (_percent / 100.0));
                BytesDoneRun.Text = FormatBytes(done);
            }
            if (!string.IsNullOrWhiteSpace(file))
            {
                CurrentFileText.Text = file.Replace('/', '\\');
            }
        }

        private void Timer_Tick(object sender, EventArgs e)
        {
            var el = ActiveElapsed;
            ElapsedText.Text = FormatTime(el);
            if (_paused || _finished) return;
            double secs = (el - _lastSample).TotalSeconds;
            long done = _totalBytes > 0 ? (long)(_totalBytes * (_percent / 100.0)) : 0;
            if (secs >= 0.15)
            {
                double inst = (done - _lastBytes) / secs;
                if (inst >= 0) _speed = _speed <= 0 ? inst : (_speed * 0.65 + inst * 0.35);
                _lastSample = el;
                _lastBytes = done;
            }
            if (_speed > 0) SpeedText.Text = FormatBytes((long)_speed) + "/s";
            if (_percent > 0 && _percent < 100 && el.TotalSeconds > 0.2)
            {
                double remain = el.TotalSeconds * (100 - _percent) / _percent;
                if (remain > 0 && remain < 86400 * 7) RemainText.Text = "约 " + FormatDuration(remain);
                else RemainText.Text = "—";
            }
            else if (_percent >= 100)
            {
                RemainText.Text = "0 秒";
            }
        }

        private TimeSpan ActiveElapsed
        {
            get
            {
                if (_job == null) return _clock.Elapsed;
                try { return _job.ActiveElapsed; } catch { return _clock.Elapsed; }
            }
        }

        private void OnCompleted(JobResult res)
        {
            Result = res;
            _finished = true;
            _timer.Stop();
            _clock.Stop();
            if (_closed) return;
            ElapsedText.Text = FormatTime(ActiveElapsed);
            PauseButton.Visibility = Visibility.Collapsed;
            if (res.Success)
            {
                _percent = 100;
                MainProgressBar.Value = 100;
                PercentText.Text = "100%";
                if (_totalBytes > 0) BytesDoneRun.Text = FormatBytes(_totalBytes);
                HeadTitleText.Text = "已完成";
                HeadSubText.Text = _title;
                CurrentFileText.Text = "";
                SpeedText.Text = "—";
                RemainText.Text = "0 秒";
                WindowTitleText.Text = "已完成 - 简单压缩";
                // 先让界面显示 100%，短暂延迟后自动关闭进度窗口，避免模态窗口停留
                CloseAfterSuccess();
                return;
            }
            else if (res.Cancelled)
            {
                HeadTitleText.Text = "已取消";
                HeadSubText.Text = "操作已取消";
                CancelButton.Content = "关闭";
                OpenFolderButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                HeadTitleText.Text = "操作失败";
                HeadSubText.Text = "7-Zip 返回错误";
                ErrorText.Text = res.Error ?? "未知错误";
                ErrorPanel.Visibility = Visibility.Visible;
                CancelButton.Content = "关闭";
                OpenFolderButton.Visibility = Visibility.Collapsed;
            }
            if (_closingByUser) CloseSafely();
        }

        private async void CloseAfterSuccess()
        {
            try { await System.Threading.Tasks.Task.Delay(220); } catch { }
            CloseSafely();
        }

        private void CloseSafely()
        {
            if (_closed) return;
            try { Close(); } catch { }
        }

        private void PauseButton_Click(object sender, RoutedEventArgs e)
        {
            if (_job == null || _finished) return;
            _job.TogglePause();
            _paused = _job.IsPaused;
            PauseText.Text = _paused ? "继续" : "暂停";
            PauseIcon.Data = Geometry.Parse(_paused
                ? "M2,1 L10,6 L2,11 Z"
                : "M2,1.5 H4.8 V10.5 H2 Z M7.2,1.5 H10 V10.5 H7.2 Z");
            HeadSubText.Text = _paused ? "已暂停" : _idleSubtitle;
            if (_paused) SpeedText.Text = "已暂停";
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            if (_finished)
            {
                CloseSafely();
                return;
            }
            if (_job != null)
            {
                _job.Cancel();
                CancelButton.IsEnabled = false;
                CancelButton.Content = "正在取消...";
                PauseButton.IsEnabled = false;
            }
        }

        private async void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            if (_finished) { CloseSafely(); return; }
            if (_job != null) _job.Cancel();
            _closingByUser = true;
            CancelButton.IsEnabled = false;
            CancelButton.Content = "正在取消...";
            // 最多等待 2 秒确保子进程退出
            var localJob = _job;
            if (localJob != null)
            {
                await System.Threading.Tasks.Task.Run(() => localJob.Wait());
            }
            CloseSafely();
        }

        private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!string.IsNullOrEmpty(_openFolder) && Directory.Exists(_openFolder))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _openFolder.TrimEnd('\\') + "\"") { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开文件夹：" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ProgressWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_finished && _job != null)
            {
                _job.Cancel();
            }
        }

        private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double v = bytes;
            int i = 0;
            while (v >= 1024 && i < units.Length - 1) { v /= 1024.0; i++; }
            if (i == 0) return v.ToString("0") + " B";
            return v.ToString(v >= 100 ? "0.0" : "0.0") + " " + units[i];
        }

        public static string FormatTime(TimeSpan t)
        {
            int h = (int)t.TotalHours;
            return string.Format("{0:00}:{1:00}:{2:00}", h, t.Minutes, t.Seconds);
        }

        private static string FormatDuration(double seconds)
        {
            if (seconds < 1) return "1 秒";
            if (seconds < 60) return Math.Ceiling(seconds) + " 秒";
            if (seconds < 3600) return ((int)(seconds / 60)) + " 分 " + ((int)(seconds % 60)) + " 秒";
            return ((int)(seconds / 3600)) + " 小时 " + ((int)((seconds % 3600) / 60)) + " 分";
        }
    }
}