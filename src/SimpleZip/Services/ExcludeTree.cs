using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;

namespace SimpleZip.Services
{
    /// <summary>
    /// 排除项选择树节点：以本次待压缩源为根，目录子项按需懒加载；
    /// 父级勾选会联动全部已加载子项，子项部分勾选时父级显示半选；未加载子项在展开后继承父级状态。
    /// </summary>
    public class ExcludeNode : INotifyPropertyChanged
    {
        private bool? _isChecked = false;
        private bool _isExpanded;
        private bool _isLoaded;

        public string FullPath { get; private set; }
        public string Name { get; private set; }
        public string RelativePath { get; private set; }
        public bool IsDirectory { get; private set; }
        public bool IsPlaceholder { get; private set; }
        public ExcludeNode Parent { get; private set; }
        public ObservableCollection<ExcludeNode> Children { get; private set; }

        public event PropertyChangedEventHandler PropertyChanged;

        public ExcludeNode(string fullPath, string name, string relativePath, bool isDirectory, ExcludeNode parent, bool placeholder = false)
        {
            FullPath = fullPath ?? "";
            Name = name ?? "";
            RelativePath = relativePath ?? "";
            IsDirectory = isDirectory;
            Parent = parent;
            IsPlaceholder = placeholder;
            Children = new ObservableCollection<ExcludeNode>();
        }

        public bool? IsChecked
        {
            get { return _isChecked; }
            set
            {
                bool target = value == true;
                if (target == true && _isChecked == true) return;
                if (target == false && _isChecked == false) return;
                SetState(target, true, true);
            }
        }

        public bool IsExpanded
        {
            get { return _isExpanded; }
            set
            {
                if (_isExpanded == value) return;
                _isExpanded = value;
                OnPropertyChanged(nameof(IsExpanded));
                if (_isExpanded && IsDirectory && !_isLoaded) EnsureChildrenLoaded();
            }
        }

        private void SetState(bool? state, bool propagateChildren, bool updateParent)
        {
            if (_isChecked == state && !propagateChildren) return;
            _isChecked = state;
            OnPropertyChanged(nameof(IsChecked));
            if (propagateChildren && IsDirectory)
            {
                foreach (var c in Children.ToList())
                {
                    if (!c.IsPlaceholder) c.SetState(state, true, false);
                }
            }
            if (updateParent && Parent != null)
                Parent.RecalculateFromChildren();
        }

        private void RecalculateFromChildren()
        {
            if (!IsDirectory || !_isLoaded) return;
            var real = Children.Where(c => !c.IsPlaceholder).ToList();
            if (real.Count == 0) return;
            bool? state;
            if (real.All(c => c.IsChecked == true)) state = true;
            else if (real.All(c => c.IsChecked == false)) state = false;
            else state = null;
            if (state == _isChecked) return;
            _isChecked = state;
            OnPropertyChanged(nameof(IsChecked));
            if (Parent != null) Parent.RecalculateFromChildren();
        }

        /// <summary>展开目录时加载直接子项；子项继承父级当前的勾选状态。</summary>
        public void EnsureChildrenLoaded()
        {
            if (!IsDirectory || _isLoaded) return;
            _isLoaded = true;
            bool? inherit = _isChecked;
            try
            {
                Children.Clear();
                string[] dirs;
                string[] files;
                try { dirs = Directory.GetDirectories(FullPath); }
                catch { dirs = new string[0]; }
                try { files = Directory.GetFiles(FullPath); }
                catch { files = new string[0]; }
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                foreach (string d in dirs)
                {
                    try
                    {
                        var attr = File.GetAttributes(d);
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue; // 避免符号链接/联接点循环
                        string name = Path.GetFileName(d.TrimEnd('\\'));
                        if (string.IsNullOrEmpty(name)) continue;
                        var child = new ExcludeNode(d, name, RelativePath + "\\" + name, true, this);
                        child.AddPlaceholderIfNeeded();
                        child._isChecked = inherit == true;
                        if (_isChecked == true) child.SetState(true, true, false);
                        Children.Add(child);
                    }
                    catch { }
                }
                foreach (string f in files)
                {
                    try
                    {
                        string name = Path.GetFileName(f);
                        if (string.IsNullOrEmpty(name)) continue;
                        var child = new ExcludeNode(f, name, RelativePath + "\\" + name, false, this);
                        child._isChecked = inherit == true;
                        Children.Add(child);
                    }
                    catch { }
                }
            }
            catch { }
            if (_isChecked == null || _isChecked == true)
                OnPropertyChanged(nameof(IsChecked));
        }

        public void AddPlaceholderIfNeeded()
        {
            if (!IsDirectory || IsPlaceholder) return;
            Children.Add(new ExcludeNode("", "正在加载…", "", false, this, true));
        }

        /// <summary>
        /// 收集当前勾选结果：整项勾选的目录输出文件夹规则并跳过其子项；
        /// 半选目录继续递归；文件节点输出文件规则。
        /// </summary>
        public void CollectSelectedRules(List<ExcludeRule> output)
        {
            if (IsPlaceholder) return;
            if (_isChecked == true)
            {
                ExcludeRule rule = ExcludeRule.ParseInput(RelativePath, IsDirectory);
                if (rule != null) output.Add(rule);
                return;
            }
            if (_isChecked == false) return;
            foreach (var c in Children) c.CollectSelectedRules(output);
        }

        private void OnPropertyChanged(string name)
        {
            try { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); } catch { }
        }
    }

    public static class ExcludeTree
    {
        /// <summary>以待压缩输入为根构建选择树，RelativePath 与 7z 压缩包内相对路径保持一致。</summary>
        public static List<ExcludeNode> BuildRoots(IEnumerable<string> inputs)
        {
            var roots = new List<ExcludeNode>();
            var fullInputs = new List<string>();
            foreach (string raw in inputs ?? Enumerable.Empty<string>())
            {
                try
                {
                    string p = Path.GetFullPath((raw ?? "").Trim().Trim('"'));
                    if ((File.Exists(p) || Directory.Exists(p)) && !fullInputs.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                        fullInputs.Add(p);
                }
                catch { }
            }
            if (fullInputs.Count == 0) return roots;
            string root = SevenZip.GetCompressionRoot(fullInputs);
            string rootTrim = (root ?? "").TrimEnd('\\');
            string prefix = rootTrim.Length > 0 ? rootTrim + "\\" : "";
            foreach (string full in fullInputs)
            {
                bool isDir = Directory.Exists(full);
                string rel = null;
                if (prefix.Length > 0 && full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    rel = full.Substring(prefix.Length);
                if (string.IsNullOrEmpty(rel))
                    rel = Path.GetFileName(full.TrimEnd('\\'));
                if (string.IsNullOrEmpty(rel)) continue;
                string name = Path.GetFileName(full.TrimEnd('\\'));
                if (string.IsNullOrEmpty(name)) name = rel;
                var node = new ExcludeNode(full, name, rel, isDir, null);
                if (isDir) node.AddPlaceholderIfNeeded();
                roots.Add(node);
            }
            return roots;
        }

        public static List<ExcludeRule> CollectSelectedRules(IEnumerable<ExcludeNode> roots)
        {
            var result = new List<ExcludeRule>();
            foreach (var r in roots ?? Enumerable.Empty<ExcludeNode>()) r.CollectSelectedRules(result);
            return result;
        }
    }
}