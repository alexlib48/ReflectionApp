using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Input;

namespace ReflectionApp.ViewModels
{
    public class ReflectionViewModel : ViewModelBase
    {
        private string? _dllPath;
        public string? DllPath
        {
            get => _dllPath;
            set
            {
                SetProperty(ref _dllPath, value);
                ((RelayCommand)LoadAssemblyCommand).RaiseCanExecuteChanged();
            }
        }

        private Type? _selectedType;
        public Type? SelectedType
        {
            get => _selectedType;
            set
            {
                SetProperty(ref _selectedType, value);
                CreatedObject = null;
                SelectedConstructor = null;
                SelectedMethod = null;
                LoadConstructorsAndMethods();
            }
        }

        private ConstructorInfo? _selectedConstructor;
        public ConstructorInfo? SelectedConstructor
        {
            get => _selectedConstructor;
            set
            {
                // Если выбираем конструктор, сбрасываем метод
                if (value != null)
                    SelectedMethod = null;
                SetProperty(ref _selectedConstructor, value);
                PopulateConstructorParameters();
                ((RelayCommand)ExecuteCommand).RaiseCanExecuteChanged();
            }
        }

        private MethodInfo? _selectedMethod;
        public MethodInfo? SelectedMethod
        {
            get => _selectedMethod;
            set
            {
                // Если выбираем метод, сбрасываем конструктор
                if (value != null)
                    SelectedConstructor = null;
                SetProperty(ref _selectedMethod, value);
                PopulateMethodParameters();
                ((RelayCommand)ExecuteCommand).RaiseCanExecuteChanged();
            }
        }

        private string? _result;
        public string? Result
        {
            get => _result;
            set => SetProperty(ref _result, value);
        }

        private object? _createdObject;
        public object? CreatedObject
        {
            get => _createdObject;
            set
            {
                SetProperty(ref _createdObject, value);
                ((RelayCommand)ExecuteCommand).RaiseCanExecuteChanged();
            }
        }

        public ObservableCollection<Type> AvailableTypes { get; } = new();
        public ObservableCollection<ConstructorInfo> Constructors { get; } = new();
        public ObservableCollection<MethodInfo> Methods { get; } = new();
        public ObservableCollection<ParameterViewModel> ConstructorParams { get; } = new();
        public ObservableCollection<ParameterViewModel> MethodParams { get; } = new();

        public ICommand LoadAssemblyCommand { get; }
        public ICommand ExecuteCommand { get; }

        public ReflectionViewModel()
        {
            string defaultPath = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..",
                "FileSystemApp", "bin", "Debug", "net10.0", "FileSystemApp.dll"
            );
            _dllPath = Path.GetFullPath(defaultPath);

            LoadAssemblyCommand = new RelayCommand(LoadAssembly, () => !string.IsNullOrWhiteSpace(DllPath) && File.Exists(DllPath));
            ExecuteCommand = new RelayCommand(Execute, CanExecute);

            OnPropertyChanged(nameof(DllPath));
        }

        private bool CanExecute()
        {
            // Режим конструктора
            if (SelectedConstructor != null)
            {
                foreach (var pvm in ConstructorParams)
                    if (!IsParameterValueValid(pvm)) return false;
                return true;
            }
            // Режим метода
            if (SelectedMethod != null)
            {
                if (CreatedObject == null) return false;
                foreach (var pvm in MethodParams)
                    if (!IsParameterValueValid(pvm)) return false;
                return true;
            }
            return false;
        }

        private bool IsParameterValueValid(ParameterViewModel pvm)
        {
            ParameterInfo? paramInfo = FindParameterInfo(pvm.Name);
            if (paramInfo == null) return false;

            bool isNullable = !paramInfo.ParameterType.IsValueType ||
                              Nullable.GetUnderlyingType(paramInfo.ParameterType) != null;
            if (isNullable && string.IsNullOrEmpty(pvm.Value))
                return true;
            return !string.IsNullOrEmpty(pvm.Value);
        }

        private ParameterInfo? FindParameterInfo(string paramName)
        {
            var ctorParams = SelectedConstructor?.GetParameters();
            if (ctorParams != null)
            {
                var found = ctorParams.FirstOrDefault(p => (p.Name ?? "param") == paramName);
                if (found != null) return found;
            }
            var methodParams = SelectedMethod?.GetParameters();
            if (methodParams != null)
            {
                var found = methodParams.FirstOrDefault(p => (p.Name ?? "arg") == paramName);
                if (found != null) return found;
            }
            return null;
        }

        private void Execute()
        {
            Result = string.Empty;

            try
            {
                // --- Режим конструктора ---
                if (SelectedConstructor != null)
                {
                    var args = ResolveParameters(SelectedConstructor.GetParameters(), ConstructorParams);
                    CreatedObject = SelectedConstructor.Invoke(args);
                    Result = $"Объект создан: {CreatedObject}";
                    // Снимаем выбор конструктора, чтобы дальше можно было выбрать метод
                    SelectedConstructor = null;
                }
                // --- Режим метода ---
                else if (SelectedMethod != null)
                {
                    if (CreatedObject == null)
                    {
                        Result = "Ошибка: объект не создан. Сначала выполните конструктор.";
                        return;
                    }
                    var args = ResolveParameters(SelectedMethod.GetParameters(), MethodParams);
                    var ret = SelectedMethod.Invoke(CreatedObject, args);
                    Result = ret?.ToString() ?? "Выполнено (void)";
                }
            }
            catch (Exception ex)
            {
                Result = $"Ошибка: {ex.InnerException?.Message ?? ex.Message}";
            }
        }

        private object?[] ResolveParameters(ParameterInfo[] paramInfos, ObservableCollection<ParameterViewModel> userInputs)
        {
            var args = new object?[paramInfos.Length];
            for (int i = 0; i < paramInfos.Length; i++)
            {
                var input = userInputs.First(p => p.Name == paramInfos[i].Name).Value;
                if (string.IsNullOrEmpty(input))
                {
                    bool isNullable = !paramInfos[i].ParameterType.IsValueType ||
                                      Nullable.GetUnderlyingType(paramInfos[i].ParameterType) != null;
                    args[i] = isNullable ? null : Convert.ChangeType(input, paramInfos[i].ParameterType);
                }
                else
                {
                    args[i] = Convert.ChangeType(input, Nullable.GetUnderlyingType(paramInfos[i].ParameterType) ?? paramInfos[i].ParameterType);
                }
            }
            return args;
        }

        // ---------- Методы загрузки ----------
        private void LoadAssembly()
        {
            AvailableTypes.Clear();
            ClearConstructorsAndMethods();
            ClearConstructorParams();
            ClearMethodParams();
            CreatedObject = null;
            SelectedConstructor = null;
            SelectedMethod = null;

            if (string.IsNullOrWhiteSpace(DllPath) || !File.Exists(DllPath)) return;

            try
            {
                var assembly = Assembly.LoadFrom(DllPath);
                var types = assembly.GetTypes()
                    .Where(t => t.IsClass && t.IsPublic && !t.IsAbstract &&
                                t.BaseType != null &&
                                t.BaseType.FullName == "FileSystemApp.Models.FileSystemElement")
                    .ToList();
                foreach (var type in types)
                    AvailableTypes.Add(type);
            }
            catch (Exception ex)
            {
                Result = $"Ошибка загрузки сборки: {ex.Message}";
            }
        }

        private void LoadConstructorsAndMethods()
        {
            ClearConstructorsAndMethods();
            ClearConstructorParams();
            ClearMethodParams();
            if (SelectedType == null) return;

            foreach (var ctor in SelectedType.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
                Constructors.Add(ctor);

            var methods = SelectedType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName);
            foreach (var m in methods)
                Methods.Add(m);
        }

        private void PopulateConstructorParameters()
        {
            ClearConstructorParams();
            if (SelectedConstructor == null) return;
            foreach (var param in SelectedConstructor.GetParameters())
            {
                var pvm = new ParameterViewModel
                {
                    Name = param.Name ?? "param",
                    Type = param.ParameterType.Name,
                    Value = string.Empty
                };
                pvm.PropertyChanged += OnConstructorParamChanged;
                ConstructorParams.Add(pvm);
            }
        }

        private void PopulateMethodParameters()
        {
            ClearMethodParams();
            if (SelectedMethod == null) return;
            foreach (var param in SelectedMethod.GetParameters())
            {
                var pvm = new ParameterViewModel
                {
                    Name = param.Name ?? "arg",
                    Type = param.ParameterType.Name,
                    Value = string.Empty
                };
                pvm.PropertyChanged += OnMethodParamChanged;
                MethodParams.Add(pvm);
            }
        }

        private void OnConstructorParamChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ParameterViewModel.Value))
                ((RelayCommand)ExecuteCommand).RaiseCanExecuteChanged();
        }

        private void OnMethodParamChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ParameterViewModel.Value))
                ((RelayCommand)ExecuteCommand).RaiseCanExecuteChanged();
        }

        private void ClearConstructorsAndMethods()
        {
            Constructors.Clear();
            Methods.Clear();
        }

        private void ClearConstructorParams()
        {
            foreach (var p in ConstructorParams) p.PropertyChanged -= OnConstructorParamChanged;
            ConstructorParams.Clear();
        }

        private void ClearMethodParams()
        {
            foreach (var p in MethodParams) p.PropertyChanged -= OnMethodParamChanged;
            MethodParams.Clear();
        }
    }

    public class ParameterViewModel : ViewModelBase
    {
        private string? _value;
        public string? Name { get; set; }
        public string? Type { get; set; }

        public string? Value
        {
            get => _value;
            set => SetProperty(ref _value, value);
        }
    }
}