using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using elevator_simulation.Commands;
using elevator_simulation.Models;
using elevator_simulation.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace elevator_simulation.ViewModels
{
    public class MainViewModel : ViewModelBase
    {
        // ==================== FIELDS ====================
        private ModelReader _reader;
        private List<HourlyFloorData> _models;
        private int _lastCheckedHour = -1;

        private int _currentHour;
        private int _targetFloor;

        public int CurrentHour
        {
            get => _currentHour;
            set
            {
                SetProperty(ref _currentHour, value);
                OnPropertyChanged(nameof(HourlyParkInfo));
            }
        }

        public int TargetFloor
        {
            get => _targetFloor;
            set
            {
                SetProperty(ref _targetFloor, value);
                OnPropertyChanged(nameof(HourlyParkInfo));
            }
        }

        public string HourlyParkInfo => $"Saat {_currentHour:00}:00  —  {_targetFloor}. kat";

        // Asansör Modelleri
        private readonly ElevatorModel _elevator;
        private readonly ElevatorModel _elevator2;

        // Timer ve Servisler
        private readonly DispatcherTimer _timer;
        private readonly MLDataCollector _mlDataCollector;

        // Simulasyon Değişkenleri
        private DateTime _simulationStartTime;
        private bool _isSimulationRunning;
        private bool _isEmergencyActive;
        // Acil durum başladığında artırılır. Böylece acil durumdan önce başlamış async
        // hareket/kapı/park işlemleri geri döndüğünde state'i tekrar bozamaz.
        private int _operationVersion = 0;
        private TimeSpan _currentSimulationTime;

        // Asansör 1 Değişkenleri
        private int _currentFloor;
        private string _elevatorState;
        private string _statusMessage;
        private string _totalTime;
        private int _passengerCount;
        private bool _isInnerPanelOpen;
        private double _doorOpenAmount;
        private bool _isProcessingRequests;
        private ObservableCollection<int> _passengerIcons;

        // Asansör 2 Değişkenleri
        private int _currentFloor2;
        private string _elevatorState2;
        private int _passengerCount2;
        private bool _isInnerPanelOpen2;
        private double _doorOpenAmount2;
        private bool _isProcessingRequests2;
        private ObservableCollection<int> _passengerIcons2;

        // Yolcu İstekleri
        private readonly List<PassengerRequest> _pendingRequests = new();
        private readonly List<PassengerRequest> _pendingRequests2 = new();
        private readonly HashSet<int> _destinationFloors = new();
        private readonly HashSet<int> _destinationFloors2 = new();
        private const int MaxCapacity = 10;

        // Kat bazlı çağrı sayacı (her kattan kaç kişi çağrı yaptı)
        private readonly Dictionary<int, int> _floorCallCounts = new();

        // Aynı kattaki birden fazla çağrının gereksiz yere farklı asansörlere bölünmesini engeller.
        // Key: çağrı katı, Value: o kata atanmış asansör numarası (1 veya 2)
        private readonly Dictionary<int, int> _floorAssignedElevator = new();

        // Uygulama / uzaktan çağrı entegrasyonu için son atanan asansör bilgisi.
        public int LastAssignedElevator { get; private set; } = 0;
        public int LastAssignedPickupFloor { get; private set; } = -1;

        // Uygulamadan hedef kat erken gelirse, yolcu bindikten sonra uygulanmak üzere bekletilir.
        private readonly Queue<int> _remoteDestinationQueue1 = new();
        private readonly Queue<int> _remoteDestinationQueue2 = new();

        // Enerji Tasarrufu Modu
        private const int ParkingFloor = 0; // Zemin kat
        private readonly TimeSpan _idleTimeBeforeParking = TimeSpan.FromSeconds(30);
        private DateTime? _elevator1IdleStartTime;
        private DateTime? _elevator2IdleStartTime;

        // Maksimum Bekleme Süresi Garantisi
        private const int MaxWaitTimeSeconds = 60;

        // Doluluk ve Performans İzleme
        private int _elevator1TotalDistance;
        private int _elevator2TotalDistance;

        // LOOK algoritması için son yön hafızası
        private int _lastDirection1 = 0;
        private int _lastDirection2 = 0;

        // ML park seyahati devam ediyor mu (skor hesabında Idle gibi değerlendirmek için)
        private bool _elevator1IsParking = false;
        private bool _elevator2IsParking = false;

        // ML tek-asansör hazır bekleme kontrolü: Boşta olan tek bir asansör yoğun katta bekletilir.
        private DateTime _lastMlStandbyCheck = DateTime.MinValue;
        private readonly TimeSpan _mlStandbyCheckInterval = TimeSpan.FromSeconds(2);

        public ObservableCollection<int> Floors { get; }

        public ObservableCollection<int> PassengerIcons
        {
            get => _passengerIcons;
            set => SetProperty(ref _passengerIcons, value);
        }

        public ObservableCollection<int> PassengerIcons2
        {
            get => _passengerIcons2;
            set => SetProperty(ref _passengerIcons2, value);
        }

        public ICommand CallElevatorCommand { get; }
        public ICommand SelectDestinationCommand { get; }
        public ICommand SelectDestinationCommand2 { get; }
        public ICommand EmergencyStopCommand { get; }

        public int CurrentFloor
        {
            get => _currentFloor;
            set => SetProperty(ref _currentFloor, value);
        }

        public int CurrentFloor2
        {
            get => _currentFloor2;
            set => SetProperty(ref _currentFloor2, value);
        }

        public string ElevatorStateDisplay
        {
            get => _elevatorState;
            set => SetProperty(ref _elevatorState, value);
        }

        public string ElevatorStateDisplay2
        {
            get => _elevatorState2;
            set => SetProperty(ref _elevatorState2, value);
        }

        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        public string TotalTime
        {
            get => _totalTime;
            set => SetProperty(ref _totalTime, value);
        }

        public int PassengerCount
        {
            get => _passengerCount;
            set
            {
                SetProperty(ref _passengerCount, value);
                OnPropertyChanged(nameof(HasPassenger));
                OnPropertyChanged(nameof(Elevator1LoadPercentage));
                OnPropertyChanged(nameof(Elevator1LoadStatus));

                PassengerIcons.Clear();
                for (int i = 0; i < value; i++)
                {
                    PassengerIcons.Add(i);
                }
            }
        }

        public int PassengerCount2
        {
            get => _passengerCount2;
            set
            {
                SetProperty(ref _passengerCount2, value);
                OnPropertyChanged(nameof(HasPassenger2));
                OnPropertyChanged(nameof(Elevator2LoadPercentage));
                OnPropertyChanged(nameof(Elevator2LoadStatus));

                PassengerIcons2.Clear();
                for (int i = 0; i < value; i++)
                {
                    PassengerIcons2.Add(i);
                }
            }
        }

        public bool HasPassenger => _passengerCount > 0;
        public bool HasPassenger2 => _passengerCount2 > 0;

        public TimeSpan CurrentSimulationTime
        {
            get => _currentSimulationTime;
            set => SetProperty(ref _currentSimulationTime, value);
        }

        public int GetDataCount() => _mlDataCollector.GetRecordCount();

        public bool IsInnerPanelOpen
        {
            get => _isInnerPanelOpen;
            set
            {
                // Z-Index'i SetProperty'den ÖNCE ayarla
                if (value)
                {
                    // Asansör 1'in popup'ını öne getir
                    Elevator1PanelZIndex = 1001;
                    Elevator2PanelZIndex = 1000;
                }
                else
                {
                    // Panel kapandığında Z-Index'i reset et
                    Elevator1PanelZIndex = 1000;
                }

                // Sonra property'yi set et
                SetProperty(ref _isInnerPanelOpen, value);
            }
        }

        public bool IsInnerPanelOpen2
        {
            get => _isInnerPanelOpen2;
            set
            {
                // Z-Index'i SetProperty'den ÖNCE ayarla
                if (value)
                {
                    // Asansör 2'nin popup'ını öne getir
                    Elevator2PanelZIndex = 1001;
                    Elevator1PanelZIndex = 1000;
                }
                else
                {
                    // Panel kapandığında Z-Index'i reset et
                    Elevator2PanelZIndex = 1000;
                }

                // Sonra property'yi set et
                SetProperty(ref _isInnerPanelOpen2, value);
            }
        }

        public double DoorOpenAmount
        {
            get => _doorOpenAmount;
            set => SetProperty(ref _doorOpenAmount, value);
        }

        public double DoorOpenAmount2
        {
            get => _doorOpenAmount2;
            set => SetProperty(ref _doorOpenAmount2, value);
        }

        // Doluluk Göstergeleri
        public string Elevator1LoadPercentage => $"{(_passengerCount * 100 / MaxCapacity)}%";
        public string Elevator2LoadPercentage => $"{(_passengerCount2 * 100 / MaxCapacity)}%";

        public string Elevator1LoadStatus => _passengerCount switch
        {
            0 => "🟢 Boş",
            <= 3 => "🟡 Az Yolcu",
            <= 7 => "🟠 Normal",
            <= 9 => "🟠 Kalabalık",
            _ => "🔴 Dolu"
        };

        public string Elevator2LoadStatus => _passengerCount2 switch
        {
            0 => "🟢 Boş",
            <= 3 => "🟡 Az Yolcu",
            <= 7 => "🟠 Normal",
            <= 9 => "🟠 Kalabalık",
            _ => "🔴 Dolu"
        };

        // İç Panel Progress Bilgileri
        private int _elevator1WaitingPassengers;
        private int _elevator2WaitingPassengers;

        public int Elevator1WaitingPassengers
        {
            get => _elevator1WaitingPassengers;
            set
            {
                SetProperty(ref _elevator1WaitingPassengers, value);
                OnPropertyChanged(nameof(Elevator1PanelTitle));
            }
        }

        public int Elevator2WaitingPassengers
        {
            get => _elevator2WaitingPassengers;
            set
            {
                SetProperty(ref _elevator2WaitingPassengers, value);
                OnPropertyChanged(nameof(Elevator2PanelTitle));
            }
        }

        public string Elevator1PanelTitle => _elevator1WaitingPassengers > 0
            ? $"🔵 ASANSÖR 1 - {_elevator1WaitingPassengers} Yolcu Hedef Seçiyor"
            : "🔵 ASANSÖR 1 - İÇ PANEL";

        public string Elevator2PanelTitle => _elevator2WaitingPassengers > 0
            ? $"🟢 ASANSÖR 2 - {_elevator2WaitingPassengers} Yolcu Hedef Seçiyor"
            : "🟢 ASANSÖR 2 - İÇ PANEL";

        // Popup Z-Index (Hangi popup öndeyse onu göstermek için)
        private int _elevator1PanelZIndex = 1000;
        private int _elevator2PanelZIndex = 1000;

        public int Elevator1PanelZIndex
        {
            get => _elevator1PanelZIndex;
            set
            {
                if (SetProperty(ref _elevator1PanelZIndex, value))
                {
                    // UI'yı zorla güncelle
                    OnPropertyChanged(nameof(Elevator1PanelZIndex));
                    OnPropertyChanged(nameof(IsElevator1PanelInteractive));
                    OnPropertyChanged(nameof(IsElevator2PanelInteractive));
                }
            }
        }

        public int Elevator2PanelZIndex
        {
            get => _elevator2PanelZIndex;
            set
            {
                if (SetProperty(ref _elevator2PanelZIndex, value))
                {
                    // UI'yı zorla güncelle
                    OnPropertyChanged(nameof(Elevator2PanelZIndex));
                    OnPropertyChanged(nameof(IsElevator1PanelInteractive));
                    OnPropertyChanged(nameof(IsElevator2PanelInteractive));
                }
            }
        }

        // Popup'ların tıklanabilirliği için property'ler
        // Eşit durumunda Elevator1 öncelikli olur (>=), böylece sadece biri aktif olur
        public bool IsElevator1PanelInteractive => _elevator1PanelZIndex >= _elevator2PanelZIndex;
        // Elevator2 sadece Z-Index'i kesinlikle daha yüksekse (>) aktif olur
        public bool IsElevator2PanelInteractive => _elevator2PanelZIndex > _elevator1PanelZIndex;

        // ==================== CONSTRUCTOR ====================

        public MainViewModel()
        {
            _reader = new ModelReader();

            string csvPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "elevator_model (1).csv");
            _models = _reader.LoadModel(csvPath);

            _elevator = new ElevatorModel();
            _elevator2 = new ElevatorModel();
            _mlDataCollector = new MLDataCollector();
            Floors = new ObservableCollection<int>();
            _passengerIcons = new ObservableCollection<int>();
            _passengerIcons2 = new ObservableCollection<int>();

            for (int i = 0; i < ElevatorModel.TotalFloors; i++)
            {
                Floors.Add(i);
            }

            CallElevatorCommand = new RelayCommand(OnCallElevator, CanCallElevator);
            SelectDestinationCommand = new RelayCommand(OnSelectDestination, CanSelectDestination);
            SelectDestinationCommand2 = new RelayCommand(OnSelectDestination2, CanSelectDestination2);
            EmergencyStopCommand = new RelayCommand(async (param) => await ExecuteEmergencyStop(), (param) => !_isEmergencyActive);

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };
            _timer.Tick += Timer_Tick;

            _currentFloor = 0;
            _currentFloor2 = 0;
            _elevatorState = "Hazır - 0. Kat";
            _elevatorState2 = "Hazır - 0. Kat";
            _statusMessage = "[Sistem Güncel] Asansörler hazır. Acil durum reseti, uygulama çağrı kontrolü ve ML hazır bekleme aktif.";
            _totalTime = "00:00:00";
            _passengerCount = 0;
            _passengerCount2 = 0;
            _isSimulationRunning = false;
            _isEmergencyActive = false;
            _isInnerPanelOpen = false;
            _isInnerPanelOpen2 = false;
            _doorOpenAmount = 0.0;
            _doorOpenAmount2 = 0.0;
            _isProcessingRequests = false;
            _isProcessingRequests2 = false;
            _elevator1IsParking = false;
            _elevator2IsParking = false;

            // Uygulama açılır açılmaz timer'ı başlat ve saatlik park konumuna git
            _simulationStartTime = DateTime.Now;
            _isSimulationRunning = true;
            _timer.Start();
            CalculateBestFloor();
        }

        // ==================== HELPER METHODS ====================

        /// <summary>
        /// Mevcut saate göre CSV'deki en yoğun katı döndürür.
        /// </summary>
        private int GetBestFloorForHour(int hour)
        {
            if (_models == null || _models.Count == 0) return 0;
            var entry = _models.FirstOrDefault(m => m.Hour == hour);
            return entry?.Floor ?? 0;
        }

        /// <summary>
        /// CSV verilerine göre mevcut saatin en yoğun katını hesaplar.
        /// Boşta uygun bir asansör varsa yalnızca TEK asansör bu katta hazır bekleme/park edilir.
        /// </summary>
        private void CalculateBestFloor()
        {
            int hour = CurrentSimulationTime.Hours;
            int bestFloor = GetBestFloorForHour(hour);

            if (bestFloor < 0 || bestFloor >= ElevatorModel.TotalFloors)
                bestFloor = 0;

            CurrentHour = hour;
            TargetFloor = bestFloor;
            _lastCheckedHour = hour;

            AddStatusMessage($"📊 [ML Güncel] Saat {hour:00}:00 için yoğun kat {bestFloor} olarak hesaplandı; yalnızca bir asansör hazır bekleme yapılacak.");
            ParkSingleIdleElevatorAtMlFloor();
        }

        /// <summary>
        /// ML hazır bekleme kuralı: Yolcu/çağrı yoksa yalnızca bir asansör yoğun katta bekler.
        /// İki asansör aynı anda ML katına gönderilmez.
        /// </summary>
        private void ParkSingleIdleElevatorAtMlFloor(bool forceLog = false)
        {
            if (_isEmergencyActive || !_isSimulationRunning)
                return;

            int targetFloor = TargetFloor;
            if (targetFloor < 0 || targetFloor >= ElevatorModel.TotalFloors)
                targetFloor = 0;

            // Zaten bir ML park hareketi sürüyorsa yeni görev başlatma.
            if (_elevator1IsParking || _elevator2IsParking)
                return;

            bool elevator1Available = IsElevatorAvailableForMlStandby(1);
            bool elevator2Available = IsElevatorAvailableForMlStandby(2);

            // Bir asansör zaten yoğun katta boş bekliyorsa, görev tamamdır; diğerini buraya gönderme.
            if (elevator1Available && _currentFloor == targetFloor)
            {
                if (forceLog)
                    AddStatusMessage($"📊 [ML Güncel] Asansör 1 zaten yoğun kat {targetFloor}. katta hazır bekliyor.");
                return;
            }

            if (elevator2Available && _currentFloor2 == targetFloor)
            {
                if (forceLog)
                    AddStatusMessage($"📊 [ML Güncel] Asansör 2 zaten yoğun kat {targetFloor}. katta hazır bekliyor.");
                return;
            }

            // İkisi de boşsa Asansör 1 hazır bekleme olarak seçilir; Asansör 1 uygun değilse Asansör 2 seçilir.
            if (elevator1Available)
            {
                _ = ParkElevator1AtMlFloor(targetFloor);
                return;
            }

            if (elevator2Available)
            {
                _ = ParkElevator2AtMlFloor(targetFloor);
                return;
            }
        }

        private bool IsElevatorAvailableForMlStandby(int elevatorNumber)
        {
            if (elevatorNumber == 1)
            {
                return _elevator.State == Models.ElevatorState.Idle &&
                       !_isProcessingRequests &&
                       _passengerCount == 0 &&
                       !_pendingRequests.Any(r => r.Status != RequestStatus.Completed) &&
                       _destinationFloors.Count == 0;
            }

            return _elevator2.State == Models.ElevatorState.Idle &&
                   !_isProcessingRequests2 &&
                   _passengerCount2 == 0 &&
                   !_pendingRequests2.Any(r => r.Status != RequestStatus.Completed) &&
                   _destinationFloors2.Count == 0;
        }

        private async Task ParkElevator1AtMlFloor(int targetFloor)
        {
            if (_currentFloor == targetFloor || _isEmergencyActive || !_isSimulationRunning)
                return;

            int operationVersion = _operationVersion;
            AddStatusMessage($"📊 [ML Güncel] Asansör 1 boşta; yoğun kat {targetFloor}. kata hazır bekleme için yönlendirildi.");

            _elevator1IsParking = true;
            int direction = targetFloor > _currentFloor ? 1 : -1;
            _elevator.State = direction > 0 ? Models.ElevatorState.MovingUp : Models.ElevatorState.MovingDown;
            ElevatorStateDisplay = direction > 0 ? "ML hazır bekleme için yukarı" : "ML hazır bekleme için aşağı";

            while (_currentFloor != targetFloor)
            {
                if (ShouldCancelNormalOperation(operationVersion) || !_elevator1IsParking)
                    return;

                // Bu asansöre gerçek çağrı gelirse ML park iptal edilir.
                if (_isProcessingRequests || _pendingRequests.Any(r => r.Status == RequestStatus.Pending) || _passengerCount > 0)
                {
                    AddStatusMessage($"📊 [ML Güncel] Asansör 1 hazır bekleme hareketi iptal edildi; yeni çağrı normal önceliğe alındı.");
                    _elevator.State = Models.ElevatorState.Idle;
                    ElevatorStateDisplay = "Beklemede";
                    _elevator1IsParking = false;
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(ElevatorModel.FloorTravelTime));

                if (ShouldCancelNormalOperation(operationVersion) || !_elevator1IsParking)
                    return;

                _elevator.CurrentFloor += direction;
                CurrentFloor = _elevator.CurrentFloor;
            }

            if (ShouldCancelNormalOperation(operationVersion))
                return;

            _elevator.State = Models.ElevatorState.Idle;
            ElevatorStateDisplay = "ML hazır bekleme - yoğun katta";
            _elevator1IsParking = false;
            AddStatusMessage($"📊 [ML Güncel] Asansör 1 yoğun kat {targetFloor}. katta hazır bekleme durumunda bekliyor.");
        }

        private async Task ParkElevator2AtMlFloor(int targetFloor)
        {
            if (_currentFloor2 == targetFloor || _isEmergencyActive || !_isSimulationRunning)
                return;

            int operationVersion = _operationVersion;
            AddStatusMessage($"📊 [ML Güncel] Asansör 2 boşta; yoğun kat {targetFloor}. kata hazır bekleme için yönlendirildi.");

            _elevator2IsParking = true;
            int direction = targetFloor > _currentFloor2 ? 1 : -1;
            _elevator2.State = direction > 0 ? Models.ElevatorState.MovingUp : Models.ElevatorState.MovingDown;
            ElevatorStateDisplay2 = direction > 0 ? "ML hazır bekleme için yukarı" : "ML hazır bekleme için aşağı";

            while (_currentFloor2 != targetFloor)
            {
                if (ShouldCancelNormalOperation(operationVersion) || !_elevator2IsParking)
                    return;

                // Bu asansöre gerçek çağrı gelirse ML park iptal edilir.
                if (_isProcessingRequests2 || _pendingRequests2.Any(r => r.Status == RequestStatus.Pending) || _passengerCount2 > 0)
                {
                    AddStatusMessage($"📊 [ML Güncel] Asansör 2 hazır bekleme hareketi iptal edildi; yeni çağrı normal önceliğe alındı.");
                    _elevator2.State = Models.ElevatorState.Idle;
                    ElevatorStateDisplay2 = "Beklemede";
                    _elevator2IsParking = false;
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(ElevatorModel.FloorTravelTime));

                if (ShouldCancelNormalOperation(operationVersion) || !_elevator2IsParking)
                    return;

                _elevator2.CurrentFloor += direction;
                CurrentFloor2 = _elevator2.CurrentFloor;
            }

            if (ShouldCancelNormalOperation(operationVersion))
                return;

            _elevator2.State = Models.ElevatorState.Idle;
            ElevatorStateDisplay2 = "ML hazır bekleme - yoğun katta";
            _elevator2IsParking = false;
            AddStatusMessage($"📊 [ML Güncel] Asansör 2 yoğun kat {targetFloor}. katta hazır bekleme durumunda bekliyor.");
        }


        private void AddStatusMessage(string message)
        {
            var timestamp = DateTime.Now.ToString("HH:mm:ss");
            var newMessage = $"[{timestamp}] {message}";

            if (string.IsNullOrEmpty(_statusMessage))
            {
                StatusMessage = newMessage;
            }
            else
            {
                StatusMessage = newMessage + "\n" + _statusMessage;
            }
        }

        private bool IsStaleOperation(int operationVersion)
        {
            return operationVersion != _operationVersion;
        }

        private bool ShouldCancelNormalOperation(int operationVersion)
        {
            return _isEmergencyActive || IsStaleOperation(operationVersion);
        }

        private void ResetElevator1ToIdleAtGround()
        {
            _elevator.CurrentFloor = 0;
            CurrentFloor = 0;
            _elevator.State = Models.ElevatorState.Idle;
            PassengerCount = 0;
            DoorOpenAmount = 0.0;
            IsInnerPanelOpen = false;
            Elevator1WaitingPassengers = 0;
            _lastDirection1 = 0;
            _elevator1IdleStartTime = null;
            _elevator1IsParking = false;
            _isProcessingRequests = false;
            ElevatorStateDisplay = "Zemin kat - hazır bekleme";
        }

        private void ResetElevator2ToIdleAtGround()
        {
            _elevator2.CurrentFloor = 0;
            CurrentFloor2 = 0;
            _elevator2.State = Models.ElevatorState.Idle;
            PassengerCount2 = 0;
            DoorOpenAmount2 = 0.0;
            IsInnerPanelOpen2 = false;
            Elevator2WaitingPassengers = 0;
            _lastDirection2 = 0;
            _elevator2IdleStartTime = null;
            _elevator2IsParking = false;
            _isProcessingRequests2 = false;
            ElevatorStateDisplay2 = "Zemin kat - hazır bekleme";
        }


        /// <summary>
        /// Asansörün bir çağrıya ne kadar uygun olduğunu hesaplar (yön bazlı optimizasyon)
        /// </summary>
        private int CalculateElevatorScore(int callingFloor, int elevatorFloor, Models.ElevatorState elevatorState, int distance, bool isBusy, bool isParking = false)
        {
            int score = 100;

            // Meşgul cezası (park yolculuğu meşgul sayılmaz)
            if (isBusy && !isParking) score -= 30;

            // Mesafe cezası — park halindeyken mesafe daha az cezalandırılır
            // çünkü park yolculuğu kesilip bu çağrıya yönelebilir
            score -= isParking ? distance * 2 : distance * 3;

            int elevatorToCall = callingFloor - elevatorFloor;

            if (isParking)
            {
                // Park seyahati sırasında gelen çağrı: asansör yönünü değiştirebilir,
                // ama mevcut konumu gerçek konumu — Idle bonusu ver
                score += 30;
            }
            else if (elevatorState == Models.ElevatorState.MovingUp && elevatorToCall > 0)
            {
                score += 40; // aynı yönde, yolda alınabilir
            }
            else if (elevatorState == Models.ElevatorState.MovingDown && elevatorToCall < 0)
            {
                score += 40;
            }
            else if (elevatorState == Models.ElevatorState.Idle)
            {
                score += 30; // boşta bekliyor
            }
            else
            {
                score -= 15; // ters yönde
            }

            return score;
        }

        /// <summary>
        /// Yolcu sayısına göre kat geçiş süresini hesaplar (ağırlık sensörü)
        /// </summary>
        private double CalculateFloorTravelTime(int passengerCount)
        {
            double baseTime = ElevatorModel.FloorTravelTime;
            double loadFactor = (double)passengerCount / MaxCapacity;

            // %100 dolulukta %20 daha yavaş (ağırlık etkisi)
            double adjustedTime = baseTime * (1 + loadFactor * 0.2);

            return adjustedTime;
        }

        /// <summary>
        /// Uzun süre bekleyen yolcuları kontrol eder ve öncelik verir
        /// </summary>
        private void CheckLongWaitingPassengers()
        {
            // Asansör 1 için kontrol
            var longWaiting1 = _pendingRequests
                .Where(r => r.Status == RequestStatus.Pending)
                .Where(r => (DateTime.Now - r.RequestTime).TotalSeconds > MaxWaitTimeSeconds)
                .OrderBy(r => r.RequestTime)
                .ToList();

            foreach (var urgent in longWaiting1)
            {
                var waitTime = (int)(DateTime.Now - urgent.RequestTime).TotalSeconds;
                AddStatusMessage($"⏱️ Uzun bekleme [Asansör 1]: Kat {urgent.PickupFloor} {waitTime}s bekledi; çağrı önceliğe alındı.");

                // İsteği listenin başına al (öncelik)
                _pendingRequests.Remove(urgent);
                _pendingRequests.Insert(0, urgent);
            }

            // Asansör 2 için kontrol
            var longWaiting2 = _pendingRequests2
                .Where(r => r.Status == RequestStatus.Pending)
                .Where(r => (DateTime.Now - r.RequestTime).TotalSeconds > MaxWaitTimeSeconds)
                .OrderBy(r => r.RequestTime)
                .ToList();

            foreach (var urgent in longWaiting2)
            {
                var waitTime = (int)(DateTime.Now - urgent.RequestTime).TotalSeconds;
                AddStatusMessage($"⏱️ Uzun bekleme [Asansör 2]: Kat {urgent.PickupFloor} {waitTime}s bekledi; çağrı önceliğe alındı.");

                // İsteği listenin başına al (öncelik)
                _pendingRequests2.Remove(urgent);
                _pendingRequests2.Insert(0, urgent);
            }
        }

        private bool IsDoorOperationState(Models.ElevatorState state)
        {
            return state == Models.ElevatorState.DoorOpening ||
                   state == Models.ElevatorState.WaitingForPassenger ||
                   state == Models.ElevatorState.DoorClosing;
        }

        private bool ElevatorCanServeSameFloor(
            int callingFloor,
            List<PassengerRequest> pendingRequests,
            HashSet<int> destinationFloors,
            int currentFloor,
            int passengerCount,
            Models.ElevatorState elevatorState)
        {
            int sameFloorPendingCount = pendingRequests.Count(r =>
                r.PickupFloor == callingFloor && r.Status == RequestStatus.Pending);

            bool hasPickupForThisFloor = sameFloorPendingCount > 0;
            bool hasScheduledStopAtThisFloor = destinationFloors.Contains(callingFloor);
            bool currentlyServingThisFloor = currentFloor == callingFloor && IsDoorOperationState(elevatorState);
            bool waitingAtThisFloor = currentFloor == callingFloor && elevatorState == Models.ElevatorState.Idle;
            bool hasCapacityForOneMore = passengerCount + sameFloorPendingCount <= MaxCapacity;

            return hasCapacityForOneMore &&
                   (hasPickupForThisFloor || hasScheduledStopAtThisFloor || currentlyServingThisFloor || waitingAtThisFloor);
        }

        private int TrySelectSameFloorElevator(int callingFloor, int load1, int load2)
        {
            // En güçlü öncelik: Bir asansör çağrı katında boş/hazır bekleme bekliyorsa çağrıyı o alır.
            // Bu, ML ile yoğun katta bekleyen asansörün çağrıyı kaçırmasını engeller.
            bool elevator1AlreadyWaitingHere = _currentFloor == callingFloor &&
                                               _elevator.State == Models.ElevatorState.Idle &&
                                               !_isProcessingRequests &&
                                               _passengerCount < MaxCapacity;

            bool elevator2AlreadyWaitingHere = _currentFloor2 == callingFloor &&
                                               _elevator2.State == Models.ElevatorState.Idle &&
                                               !_isProcessingRequests2 &&
                                               _passengerCount2 < MaxCapacity;

            if (elevator1AlreadyWaitingHere && !elevator2AlreadyWaitingHere) return 1;
            if (elevator2AlreadyWaitingHere && !elevator1AlreadyWaitingHere) return 2;
            if (elevator1AlreadyWaitingHere && elevator2AlreadyWaitingHere) return load1 <= load2 ? 1 : 2;

            // Daha önce bu kata atanmış asansör varsa sadece hâlâ gerçekten o kata hizmet edebiliyorsa koru.
            // Stale/eski kat ataması varsa temizle; yoksa uzak asansör yanlış seçilebilir.
            if (_floorAssignedElevator.TryGetValue(callingFloor, out int assignedElevator))
            {
                if (assignedElevator == 1)
                {
                    bool assignmentStillValid = ElevatorCanServeSameFloor(callingFloor, _pendingRequests, _destinationFloors, _currentFloor, _passengerCount, _elevator.State);
                    if (assignmentStillValid) return 1;
                }

                if (assignedElevator == 2)
                {
                    bool assignmentStillValid = ElevatorCanServeSameFloor(callingFloor, _pendingRequests2, _destinationFloors2, _currentFloor2, _passengerCount2, _elevator2.State);
                    if (assignmentStillValid) return 2;
                }

                _floorAssignedElevator.Remove(callingFloor);
            }

            bool canElevator1 = ElevatorCanServeSameFloor(callingFloor, _pendingRequests, _destinationFloors, _currentFloor, _passengerCount, _elevator.State);
            bool canElevator2 = ElevatorCanServeSameFloor(callingFloor, _pendingRequests2, _destinationFloors2, _currentFloor2, _passengerCount2, _elevator2.State);

            if (canElevator1 && !canElevator2) return 1;
            if (canElevator2 && !canElevator1) return 2;
            if (canElevator1 && canElevator2) return load1 <= load2 ? 1 : 2;

            return 0;
        }

        // ==================== COMMAND HANDLERS ====================

        private bool CanCallElevator(object? parameter)
        {
            return !_isEmergencyActive &&
                   parameter is int floor &&
                   floor >= 0 &&
                   floor < ElevatorModel.TotalFloors;
        }

        private async void OnCallElevator(object? parameter)
        {
            if (parameter is not int callingFloor) return;

            if (_isEmergencyActive)
            {
                AddStatusMessage("🚨 Acil mod aktif: yeni çağrı reddedildi. Sistem reset tamamlanana kadar çağrı almayacak.");
                return;
            }

            if (callingFloor < 0 || callingFloor >= ElevatorModel.TotalFloors)
            {
                AddStatusMessage($"⚠️ Geçersiz çağrı katı: {callingFloor}. Kat aralığı 0-{ElevatorModel.TotalFloors - 1} olmalı.");
                return;
            }

            if (!_isSimulationRunning)
            {
                _simulationStartTime = DateTime.Now;
                _timer.Start();
                _isSimulationRunning = true;
            }

            if (!_floorCallCounts.ContainsKey(callingFloor))
                _floorCallCounts[callingFloor] = 0;
            _floorCallCounts[callingFloor]++;

            // ── Her iki asansörün o kata olan uzaklığı ve yük durumu ─────────
            int distance1 = Math.Abs(_currentFloor  - callingFloor);
            int distance2 = Math.Abs(_currentFloor2 - callingFloor);

            bool el1Busy = _isProcessingRequests || (_elevator.State != Models.ElevatorState.Idle && !_elevator1IsParking);
            bool el2Busy = _isProcessingRequests2 || (_elevator2.State != Models.ElevatorState.Idle && !_elevator2IsParking);

            // Bekleyen istek yükü (o asansörde kaç pending var)
            int load1 = _pendingRequests.Count(r  => r.Status == RequestStatus.Pending);
            int load2 = _pendingRequests2.Count(r => r.Status == RequestStatus.Pending);

            // ── Aynı kat toplama kuralı ───────────────────────────────────────
            // Aynı katta birden fazla çağrı varsa önce o kata atanmış asansör korunur.
            int selected = TrySelectSameFloorElevator(callingFloor, load1, load2);
            int sameFloorCallCount = _floorCallCounts.TryGetValue(callingFloor, out int countAtFloor) ? countAtFloor : 1;

            if (selected != 0)
            {
                AddStatusMessage($"[Aynı Kat Gruplama] Kat {callingFloor}: {sameFloorCallCount} çağrı aynı serviste tutuldu → Asansör {selected}.");
            }
            else
            {
                // ── Skor hesapla ─────────────────────────────────────────────
                int score1 = CalculateElevatorScore(callingFloor, _currentFloor,  _elevator.State,  distance1, el1Busy, _elevator1IsParking);
                int score2 = CalculateElevatorScore(callingFloor, _currentFloor2, _elevator2.State, distance2, el2Busy, _elevator2IsParking);

                // Yük dengeleme: daha az bekleyeni olan asansöre bonus
                if (load1 > load2) score2 += (load1 - load2) * 5;
                else if (load2 > load1) score1 += (load2 - load1) * 5;

                // Eğer her iki skor da çok yakınsa (fark ≤10) daha az yüklüye git
                if (Math.Abs(score1 - score2) <= 10)
                {
                    if (load1 <= load2) score1 += 15;
                    else                score2 += 15;
                }

                selected = score2 > score1 ? 2 : 1;
                AddStatusMessage($"[Akıllı Seçim] A1 skor:{score1} yük:{load1}, A2 skor:{score2} yük:{load2} → Asansör {selected} görevlendirildi.");
            }

            LastAssignedElevator = selected;
            LastAssignedPickupFloor = callingFloor;

            // Bu kata yapılan sonraki çağrılar, kapasite uygunsa aynı asansöre eklensin.
            _floorAssignedElevator[callingFloor] = selected;

            if (selected == 1)
                await HandleElevatorCall(callingFloor, 1, _currentFloor, _pendingRequests);
            else
                await HandleElevatorCall(callingFloor, 2, _currentFloor2, _pendingRequests2);
        }

        private async Task HandleElevatorCall(int callingFloor, int elevatorNumber, int currentFloor, List<PassengerRequest> pendingRequests)
        {
            var request = new PassengerRequest(callingFloor);
            request.SimulationTime = CurrentSimulationTime;
            request.ElevatorFloorAtRequest = currentFloor;
            request.RequestTime = DateTime.Now;

            pendingRequests.Add(request);

            AddStatusMessage($"[{CurrentSimulationTime:hh\\:mm}] Kat {callingFloor} çağrısı alındı ve Asansör {elevatorNumber} listesine eklendi.");

            int floorDistance = Math.Abs(callingFloor - currentFloor);

            var elevatorState = elevatorNumber switch
            {
                1 => _elevator.State.ToString(),
                2 => _elevator2.State.ToString(),
                _ => "Unknown"
            };

            var passengerCount = elevatorNumber switch
            {
                1 => _passengerCount,
                2 => _passengerCount2,
                _ => 0
            };

            _mlDataCollector.RecordRequest(
                CurrentSimulationTime,
                callingFloor,
                currentFloor,
                -1,
                floorDistance,
                $"Asansör {elevatorNumber}",
                0,
                passengerCount,
                elevatorState
            );

            bool isIdleState = elevatorNumber switch
            {
                // Park seyahatindeki asansör de idle gibi davranabilir (çağrı keser park'ı)
                1 => _elevator.State == Models.ElevatorState.Idle || _elevator1IsParking,
                2 => _elevator2.State == Models.ElevatorState.Idle || _elevator2IsParking,
                _ => false
            };

            bool isProcessing = elevatorNumber switch
            {
                1 => _isProcessingRequests,
                2 => _isProcessingRequests2,
                _ => false
            };

            // ML park yolculuğundayken çağrı seçildiyse parkı kes ve normal çağrı işlemine geç.
            if (elevatorNumber == 1 && _elevator1IsParking)
            {
                _elevator1IsParking = false;
                _elevator.State = Models.ElevatorState.Idle;
                ElevatorStateDisplay = "Beklemede";
                AddStatusMessage($"📊 [ML Güncel] Asansör 1 hazır bekleme görevinden çıkarıldı; Kat {callingFloor} çağrısına yönleniyor.");
            }

            if (elevatorNumber == 2 && _elevator2IsParking)
            {
                _elevator2IsParking = false;
                _elevator2.State = Models.ElevatorState.Idle;
                ElevatorStateDisplay2 = "Beklemede";
                AddStatusMessage($"📊 [ML Güncel] Asansör 2 hazır bekleme görevinden çıkarıldı; Kat {callingFloor} çağrısına yönleniyor.");
            }

            // Aynı katta bile olunsa tek yolculu özel HandleSameFloorPickup kullanılmaz.
            // Tüm çağrılar ProcessRequests içindeki current-floor stop logic ile işlenir.
            // Böylece aynı kattan 2 çağrı gelirse 2 yolcu birlikte alınır ve çağrı sayacı doğru azalır.
            if (!isProcessing)
            {
                switch (elevatorNumber)
                {
                    case 1: await ProcessRequests(); break;
                    case 2: await ProcessRequests2(); break;
                }
            }
        }

        /// <summary>
        /// Uygulama / mobil panel hedef kat gönderdiğinde doğru asansöre yönlendirir.
        /// Hedef kat, yolcu henüz asansöre binmeden gelirse sıraya alınır ve pickup sonrası uygulanır.
        /// </summary>
        public int SelectDestinationFromRemote(int targetFloor)
        {
            if (_isEmergencyActive)
            {
                AddStatusMessage("🚨 Acil mod aktif: hedef kat komutu reddedildi. Reset tamamlandıktan sonra tekrar gönderilmeli.");
                return 0;
            }

            if (targetFloor < 0 || targetFloor >= ElevatorModel.TotalFloors)
                return 0;

            // Önce açık olan iç paneli dikkate al.
            if (_isInnerPanelOpen && _passengerCount > 0 && targetFloor != _currentFloor)
            {
                OnSelectDestination(targetFloor);
                return 1;
            }

            if (_isInnerPanelOpen2 && _passengerCount2 > 0 && targetFloor != _currentFloor2)
            {
                OnSelectDestination2(targetFloor);
                return 2;
            }

            // Panel henüz açılmadıysa son atanan asansöre göre hedefi beklet.
            if (LastAssignedElevator == 1)
            {
                _remoteDestinationQueue1.Enqueue(targetFloor);
                AddStatusMessage($"[Uygulama] Hedef {targetFloor}. kat Asansör 1 için sıraya alındı; yolcu binince uygulanacak.");
                return 1;
            }

            if (LastAssignedElevator == 2)
            {
                _remoteDestinationQueue2.Enqueue(targetFloor);
                AddStatusMessage($"[Uygulama] Hedef {targetFloor}. kat Asansör 2 için sıraya alındı; yolcu binince uygulanacak.");
                return 2;
            }

            return 0;
        }

        private void ApplyQueuedRemoteDestinationsForElevator1(List<PassengerRequest> pickedUpPassengers)
        {
            foreach (var passenger in pickedUpPassengers.Where(r => r.DestinationFloor == -1).ToList())
            {
                if (_remoteDestinationQueue1.Count == 0) break;
                int targetFloor = _remoteDestinationQueue1.Dequeue();
                if (targetFloor == _currentFloor) continue;

                passenger.DestinationFloor = targetFloor;
                _destinationFloors.Add(targetFloor);
                AddStatusMessage($"[Uygulama] Asansör 1 yolcusu için bekleyen hedef uygulandı: {targetFloor}. kat.");
            }
        }

        private void ApplyQueuedRemoteDestinationsForElevator2(List<PassengerRequest> pickedUpPassengers)
        {
            foreach (var passenger in pickedUpPassengers.Where(r => r.DestinationFloor == -1).ToList())
            {
                if (_remoteDestinationQueue2.Count == 0) break;
                int targetFloor = _remoteDestinationQueue2.Dequeue();
                if (targetFloor == _currentFloor2) continue;

                passenger.DestinationFloor = targetFloor;
                _destinationFloors2.Add(targetFloor);
                AddStatusMessage($"[Uygulama] Asansör 2 yolcusu için bekleyen hedef uygulandı: {targetFloor}. kat.");
            }
        }

        private bool CanSelectDestination(object? parameter)
        {
            return !_isEmergencyActive &&
                   parameter is int targetFloor &&
                   _isInnerPanelOpen &&
                   targetFloor != _currentFloor &&
                   _passengerCount > 0;
        }

        private bool CanSelectDestination2(object? parameter)
        {
            return !_isEmergencyActive &&
                   parameter is int targetFloor &&
                   _isInnerPanelOpen2 &&
                   targetFloor != _currentFloor2 &&
                   _passengerCount2 > 0;
        }

        private void OnSelectDestination(object? parameter)
        {
            if (_isEmergencyActive) return;

            if (parameter is int targetFloor)
            {
                var lastPickedUp = _pendingRequests
                    .Where(r => r.Status == RequestStatus.PickedUp && r.DestinationFloor == -1)
                    .OrderByDescending(r => r.PickupFloor == _currentFloor)
                    .FirstOrDefault();

                if (lastPickedUp != null)
                {
                    lastPickedUp.DestinationFloor = targetFloor;
                    _destinationFloors.Add(targetFloor);
                    AddStatusMessage($"[Asansör 1] Kat {lastPickedUp.PickupFloor}: Yolcu bindi, {targetFloor}. kata gidecek");
                }
            }
        }

        private void OnSelectDestination2(object? parameter)
        {
            if (_isEmergencyActive) return;

            if (parameter is int targetFloor)
            {
                var lastPickedUp = _pendingRequests2
                    .Where(r => r.Status == RequestStatus.PickedUp && r.DestinationFloor == -1)
                    .OrderByDescending(r => r.PickupFloor == _currentFloor2)
                    .FirstOrDefault();

                if (lastPickedUp != null)
                {
                    lastPickedUp.DestinationFloor = targetFloor;
                    _destinationFloors2.Add(targetFloor);
                    AddStatusMessage($"[Asansör 2] Kat {lastPickedUp.PickupFloor}: Yolcu bindi, {targetFloor}. kata gidecek");
                }
            }
        }

        // ==================== ASANSÖR 1 İŞLEMLERİ ====================

        private async Task HandleSameFloorPickup(PassengerRequest request)
        {
            if (_passengerCount >= MaxCapacity)
            {
                AddStatusMessage($"Kat {_currentFloor}: Kapasite dolu ({MaxCapacity}/{MaxCapacity})");
                request.Status = RequestStatus.Completed;
                return;
            }

            _elevator.State = Models.ElevatorState.DoorOpening;
            ElevatorStateDisplay = "Kapı Açılıyor";
            await AnimateDoor(0.0, 1.0, ElevatorModel.DoorOperationTime);

            _elevator.State = Models.ElevatorState.WaitingForPassenger;
            ElevatorStateDisplay = "Yolcu Biniyor";
            await Task.Delay(TimeSpan.FromSeconds(ElevatorModel.WaitingTime));

            request.Status = RequestStatus.PickedUp;
            PassengerCount++;

            var waitTimeSeconds = (int)(DateTime.Now - request.RequestTime).TotalSeconds;
            request.WaitTimeSeconds = waitTimeSeconds;

            int floorDistance = Math.Abs(request.PickupFloor - request.ElevatorFloorAtRequest);

            _mlDataCollector.RecordRequest(
                CurrentSimulationTime,
                request.PickupFloor,
                request.ElevatorFloorAtRequest,
                -1,
                floorDistance,
                "Asansör 1",
                waitTimeSeconds,
                _passengerCount,
                "PickedUp"
            );

            AddStatusMessage($"[Asansör 1] Kat {_currentFloor}: Yolcu bindi (Bekleme: {waitTimeSeconds}s) | Doluluk: {Elevator1LoadStatus} ({Elevator1LoadPercentage})");

            // Sayacı güncelle
            if (_floorCallCounts.ContainsKey(_currentFloor))
            {
                _floorCallCounts[_currentFloor] = Math.Max(0, _floorCallCounts[_currentFloor] - 1);
                if (_floorCallCounts[_currentFloor] == 0)
                {
                    _floorCallCounts.Remove(_currentFloor);
                    _floorAssignedElevator.Remove(_currentFloor);
                }
            }

            // Hedef kat seçimi için paneli aç
            IsInnerPanelOpen = true;

            int waitCount = 0;
            while (request.DestinationFloor == -1 && waitCount < 300)
            {
                await Task.Delay(100);
                waitCount++;
            }

            // Hedef kat seçildiyse kaydet; seçilmediyse yolcuyu indir
            if (request.DestinationFloor != -1)
            {
                _destinationFloors.Add(request.DestinationFloor);
            }
            else
            {
                // Süre doldu, yolcu kat seçmedi → asansörden at
                request.Status = RequestStatus.Completed;
                PassengerCount--;
                AddStatusMessage($"[Asansör 1] Kat {_currentFloor}: Yolcu hedef seçmedi, asansörden çıkarıldı!");
            }

            IsInnerPanelOpen = false;

            ElevatorStateDisplay = "Kapı Kapanıyor";
            await Task.Delay(TimeSpan.FromSeconds(1.0));

            _elevator.State = Models.ElevatorState.DoorClosing;
            await AnimateDoor(1.0, 0.0, ElevatorModel.DoorOperationTime);

            if (request.DestinationFloor != -1 && !_isProcessingRequests)
            {
                await ProcessRequests();
            }
        }

        private async Task ProcessRequests()
        {
            int operationVersion = _operationVersion;
            _isProcessingRequests = true;

            while (_pendingRequests.Any(r => r.Status != RequestStatus.Completed) ||
                   _destinationFloors.Count > 0)
            {
                if (ShouldCancelNormalOperation(operationVersion))
                    return;
                // First handle pickup/drop-off operations on the current floor.
                // This prevents direction calculation from calling Min/Max when the only stop is the current floor.
                bool currentHasDropOff = _destinationFloors.Contains(_currentFloor);
                var currentPickupRequests = _pendingRequests
                    .Where(r => r.PickupFloor == _currentFloor && r.Status == RequestStatus.Pending)
                    .ToList();

                if (currentHasDropOff || currentPickupRequests.Any())
                {
                    await HandleStopOperations(_currentFloor, currentHasDropOff, currentPickupRequests, operationVersion);
                    if (ShouldCancelNormalOperation(operationVersion))
                        return;
                    continue;
                }

                var direction = DetermineDirection();
                AddStatusMessage($"[LOOK-1] Yön={direction}, LastDir={_lastDirection1}, Kat={_currentFloor}, Dest=[{string.Join(",", _destinationFloors)}], Pickup=[{string.Join(",", _pendingRequests.Where(r => r.Status == RequestStatus.Pending).Select(r => r.PickupFloor))}]");

                if (direction == 0)
                {
                    _elevator.State = Models.ElevatorState.Idle;
                    ElevatorStateDisplay = "Beklemede";
                    await Task.Delay(500);
                    continue;
                }

                var stopsInDirection = GetAllStopsInDirection(direction);

                if (!stopsInDirection.Any())
                {
                    await Task.Delay(100);
                    continue;
                }

                var nextStop = stopsInDirection.First();

                _elevator.State = direction > 0
                    ? Models.ElevatorState.MovingUp
                    : Models.ElevatorState.MovingDown;
                ElevatorStateDisplay = direction > 0 ? "Yukarı Gidiyor" : "Aşağı Gidiyor";
                _lastDirection1 = direction; // yön hafızasını güncelle

                // Ağırlık bazlı hız ayarı
                double travelTime = CalculateFloorTravelTime(_passengerCount);
                await Task.Delay(TimeSpan.FromSeconds(travelTime));

                if (ShouldCancelNormalOperation(operationVersion))
                    return;

                if (direction > 0)
                {
                    _elevator.CurrentFloor++;
                    _elevator1TotalDistance++;
                }
                else
                {
                    _elevator.CurrentFloor--;
                    _elevator1TotalDistance++;
                }

                CurrentFloor = _elevator.CurrentFloor;

                if (_elevator.CurrentFloor == nextStop)
                {
                    bool hasDropOff = _destinationFloors.Contains(nextStop);
                    var pickupRequests = _pendingRequests
                        .Where(r => r.PickupFloor == nextStop && r.Status == RequestStatus.Pending)
                        .ToList();

                    if (hasDropOff || pickupRequests.Any())
                    {
                        await HandleStopOperations(nextStop, hasDropOff, pickupRequests, operationVersion);
                        if (ShouldCancelNormalOperation(operationVersion))
                            return;
                    }
                }
            }

            if (ShouldCancelNormalOperation(operationVersion))
                return;

            _isProcessingRequests = false;
            _elevator.State = Models.ElevatorState.Idle;
            ElevatorStateDisplay = "Beklemede";
            AddStatusMessage("[Asansör 1] Tüm görevler tamamlandı; ML hazır bekleme kontrolü yeniden çalıştırılıyor.");
            ParkSingleIdleElevatorAtMlFloor();
        }

        private List<int> GetAllStopsInDirection(int direction)
        {
            var stops = new HashSet<int>();

            if (direction > 0)
            {
                foreach (var floor in _destinationFloors.Where(f => f > _currentFloor))
                {
                    stops.Add(floor);
                }

                foreach (var request in _pendingRequests.Where(r => r.Status == RequestStatus.Pending && r.PickupFloor > _currentFloor))
                {
                    stops.Add(request.PickupFloor);
                }

                return stops.OrderBy(f => f).ToList();
            }
            else if (direction < 0)
            {
                foreach (var floor in _destinationFloors.Where(f => f < _currentFloor))
                {
                    stops.Add(floor);
                }

                foreach (var request in _pendingRequests.Where(r => r.Status == RequestStatus.Pending && r.PickupFloor < _currentFloor))
                {
                    stops.Add(request.PickupFloor);
                }

                return stops.OrderByDescending(f => f).ToList();
            }

            return new List<int>();
        }

        private int DetermineDirection()
        {
            // LOOK Algoritması: drop-off + pending pickup katlarını tek kümede toplar.
            // _lastDirection1 ile yön hafızası korunur (kapı açılıp kapandıktan sonra da).
            var allStops = new HashSet<int>();
            foreach (var f in _destinationFloors)
                allStops.Add(f);
            foreach (var r in _pendingRequests.Where(r => r.Status == RequestStatus.Pending))
                allStops.Add(r.PickupFloor);

            if (!allStops.Any())
            {
                _lastDirection1 = 0;
                return 0;
            }

            bool hasUp   = allStops.Any(f => f > _currentFloor);
            bool hasDown = allStops.Any(f => f < _currentFloor);

            // Mevcut yönde (hafızadan) durak varsa devam et
            if (_lastDirection1 == 1  && hasUp)   return  1;
            if (_lastDirection1 == -1 && hasDown) return -1;

            // Hafıza tükendi veya 0 — state'e bak
            if (_elevator.State == Models.ElevatorState.MovingUp   && hasUp)   return  1;
            if (_elevator.State == Models.ElevatorState.MovingDown && hasDown) return -1;

            // Tek yönde durak varsa
            if (hasUp   && !hasDown) return  1;
            if (hasDown && !hasUp)   return -1;

            // Mevcut kat dışında durak yoksa bekle.
            if (!hasUp && !hasDown) return 0;

            // Her iki yanda da durak var → en yakın tarafa git
            int closestUp   = allStops.Where(f => f > _currentFloor).Min();
            int closestDown = allStops.Where(f => f < _currentFloor).Max();
            return (closestUp - _currentFloor) <= (_currentFloor - closestDown) ? 1 : -1;
        }
        private async Task HandleStopOperations(int floor, bool hasDropOff, List<PassengerRequest> pickupRequests, int operationVersion)
        {
            if (ShouldCancelNormalOperation(operationVersion)) return;

            _elevator.State = Models.ElevatorState.DoorOpening;
            ElevatorStateDisplay = "Kapı Açılıyor";
            await AnimateDoor(0.0, 1.0, ElevatorModel.DoorOperationTime);
            if (ShouldCancelNormalOperation(operationVersion)) return;

            if (hasDropOff)
            {
                _elevator.State = Models.ElevatorState.WaitingForPassenger;
                ElevatorStateDisplay = "Yolcu İniyor";
                await Task.Delay(TimeSpan.FromSeconds(ElevatorModel.WaitingTime));
                if (ShouldCancelNormalOperation(operationVersion)) return;

                var completedRequests = _pendingRequests
                    .Where(r => r.Status == RequestStatus.PickedUp && r.DestinationFloor == floor)
                    .ToList();

                foreach (var req in completedRequests)
                {
                    req.Status = RequestStatus.Completed;
                    PassengerCount--;

                    var totalTravelTime = (int)(DateTime.Now - req.RequestTime).TotalSeconds;
                    int floorDistance = Math.Abs(req.DestinationFloor - req.PickupFloor);

                    _mlDataCollector.RecordRequest(
                        CurrentSimulationTime,
                        req.PickupFloor,
                        req.ElevatorFloorAtRequest,
                        req.DestinationFloor,
                        floorDistance,
                        "Asansör 1",
                        totalTravelTime,
                        _passengerCount,
                        "Completed"
                    );

                    AddStatusMessage($"Kat {floor}: Yolcu indi (Toplam süre: {totalTravelTime} saniye, Mesafe: {floorDistance} kat)");
                }

                _destinationFloors.Remove(floor);
            }

            // Drop-off sırasında aynı kattan yeni çağrı geldiyse listeyi tekrar oku.
            // Böylece kapı kapanmadan önce yeni yolcu da aynı durakta alınabilir.
            pickupRequests = _pendingRequests
                .Where(r => r.PickupFloor == floor && r.Status == RequestStatus.Pending)
                .ToList();

            if (pickupRequests.Any() && _passengerCount < MaxCapacity)
            {
                int waitingCallsAtFloor = _floorCallCounts.TryGetValue(floor, out int callsAtFloor) ? callsAtFloor : pickupRequests.Count;
                AddStatusMessage($"[Asansör 1] Kat {floor}: {waitingCallsAtFloor} çağrı algılandı, {pickupRequests.Count} yolcu alınacak");

                _elevator.State = Models.ElevatorState.WaitingForPassenger;
                ElevatorStateDisplay = "Yolcu Biniyor";
                await Task.Delay(TimeSpan.FromSeconds(ElevatorModel.WaitingTime));
                if (ShouldCancelNormalOperation(operationVersion)) return;

                int pickupCount = 0;
                int remainingPassengers = 0;

                // Önce tüm yolcuları bin
                foreach (var request in pickupRequests)
                {
                    if (_passengerCount >= MaxCapacity)
                    {
                        remainingPassengers++;
                        AddStatusMessage($"[Asansör 1] Kat {floor}: Kapasite dolu, yolcu alınamadı");
                        continue;
                    }

                    request.Status = RequestStatus.PickedUp;
                    PassengerCount++;
                    pickupCount++;

                    var waitTimeSeconds = (int)(DateTime.Now - request.RequestTime).TotalSeconds;
                    request.WaitTimeSeconds = waitTimeSeconds;

                    int floorDistance = Math.Abs(request.PickupFloor - request.ElevatorFloorAtRequest);

                    _mlDataCollector.RecordRequest(
                        CurrentSimulationTime,
                        request.PickupFloor,
                        request.ElevatorFloorAtRequest,
                        -1,
                        floorDistance,
                        "Asansör 1",
                        waitTimeSeconds,
                        _passengerCount,
                        "PickedUp"
                    );

                    AddStatusMessage($"[Asansör 1] Kat {floor}: Yolcu bindi (Bekleme: {waitTimeSeconds}s) | Doluluk: {Elevator1LoadStatus} ({Elevator1LoadPercentage})");
                }

                // Şimdi TÜM yolcular için hedef kat seçimini bekle
                IsInnerPanelOpen = true;

                var pickedUpPassengers = pickupRequests.Where(r => r.Status == RequestStatus.PickedUp).ToList();
                ApplyQueuedRemoteDestinationsForElevator1(pickedUpPassengers);

                if (pickedUpPassengers.Any())
                {
                    Elevator1WaitingPassengers = pickedUpPassengers.Count;
                    AddStatusMessage($"[Asansör 1] Kat {floor}: {pickedUpPassengers.Count} yolcu hedef kat seçiyor...");

                    int maxWaitCount = 300; // 30 saniye toplam
                    int waitCount = 0;

                    // Tüm yolcular hedef katlarını seçene kadar bekle
                    while (pickedUpPassengers.Any(r => r.DestinationFloor == -1) && waitCount < maxWaitCount)
                    {
                        await Task.Delay(100);
                        if (ShouldCancelNormalOperation(operationVersion)) return;
                        waitCount++;

                        // Progress güncelle (kaç kişi seçti)
                        int selectedCount = pickedUpPassengers.Count(r => r.DestinationFloor != -1);
                        Elevator1WaitingPassengers = pickedUpPassengers.Count - selectedCount;
                    }

                    // Hedef katlarını seçenleri kaydet; seçmeyenleri asansörden at
                    foreach (var passenger in pickedUpPassengers)
                    {
                        if (passenger.DestinationFloor != -1)
                        {
                            _destinationFloors.Add(passenger.DestinationFloor);
                        }
                        else
                        {
                            // Süre doldu, yolcu kat seçmedi → asansörden at
                            passenger.Status = RequestStatus.Completed;
                            PassengerCount--;
                            AddStatusMessage($"[Asansör 1] Kat {floor}: Yolcu hedef seçmedi, asansörden çıkarıldı!");
                        }
                    }
                }

                Elevator1WaitingPassengers = 0;
                IsInnerPanelOpen = false;

                // Bu kattan alınan yolcu sayısı kadar sayacı azalt
                if (_floorCallCounts.ContainsKey(floor))
                {
                    _floorCallCounts[floor] = Math.Max(0, _floorCallCounts[floor] - pickupCount);
                    if (_floorCallCounts[floor] == 0)
                    {
                        _floorCallCounts.Remove(floor);
                        _floorAssignedElevator.Remove(floor);
                    }
                }

                // Eğer kapasite doldu ve hala bekleyen yolcular varsa, Asansör 2'yi çağır
                if (remainingPassengers > 0 && !_isProcessingRequests2)
                {
                    // Bekleyen istekleri Asansör 2'ye aktar
                    var unhandledRequests = pickupRequests.Where(r => r.Status == RequestStatus.Pending).ToList();
                    if (unhandledRequests.Any())
                    {
                        AddStatusMessage($"[Asansör 1] Kat {floor}: {remainingPassengers} yolcu için Asansör 2 çağrılıyor");

                        // Asansör 2'nin bu kata gönderilmediğinden emin ol
                        bool elevator2AlreadyAssigned = _pendingRequests2.Any(r =>
                            r.PickupFloor == floor && r.Status == RequestStatus.Pending);

                        if (!elevator2AlreadyAssigned)
                        {
                            // İlk bekleyen isteği Asansör 2'ye aktar
                            var firstUnhandled = unhandledRequests.First();
                            firstUnhandled.Status = RequestStatus.Pending; // Reset status
                            _pendingRequests.Remove(firstUnhandled);
                            _pendingRequests2.Add(firstUnhandled);

                            // Asansör 2'nin işlemeye başlamasını tetikle
                            if (!_isProcessingRequests2)
                            {
                                _ = ProcessRequests2();
                            }
                        }
                    }
                }
            }

            ElevatorStateDisplay = "Kapı Kapanıyor";
            await Task.Delay(TimeSpan.FromSeconds(1.0));
            if (ShouldCancelNormalOperation(operationVersion)) return;

            _elevator.State = Models.ElevatorState.DoorClosing;
            await AnimateDoor(1.0, 0.0, ElevatorModel.DoorOperationTime);
        }

        private async Task AnimateDoor(double from, double to, double durationSeconds)
        {
            int steps = 20;
            double increment = (to - from) / steps;
            double delay = (durationSeconds * 1000) / steps;

            for (int i = 0; i < steps; i++)
            {
                DoorOpenAmount = from + (increment * i);
                await Task.Delay((int)delay);
            }

            DoorOpenAmount = to;
        }

        // ==================== ASANSÖR 2 İŞLEMLERİ ====================

        private async Task HandleSameFloorPickup2(PassengerRequest request)
        {
            if (_passengerCount2 >= MaxCapacity)
            {
                AddStatusMessage($"[Asansör 2] Kat {_currentFloor2}: Kapasite dolu ({MaxCapacity}/{MaxCapacity})");
                request.Status = RequestStatus.Completed;
                return;
            }

            _elevator2.State = Models.ElevatorState.DoorOpening;
            ElevatorStateDisplay2 = "Kapı Açılıyor";
            await AnimateDoor2(0.0, 1.0, ElevatorModel.DoorOperationTime);

            _elevator2.State = Models.ElevatorState.WaitingForPassenger;
            ElevatorStateDisplay2 = "Yolcu Biniyor";
            await Task.Delay(TimeSpan.FromSeconds(ElevatorModel.WaitingTime));

            request.Status = RequestStatus.PickedUp;
            PassengerCount2++;

            var waitTimeSeconds = (int)(DateTime.Now - request.RequestTime).TotalSeconds;
            request.WaitTimeSeconds = waitTimeSeconds;

            int floorDistance = Math.Abs(request.PickupFloor - request.ElevatorFloorAtRequest);

            _mlDataCollector.RecordRequest(
                CurrentSimulationTime,
                request.PickupFloor,
                request.ElevatorFloorAtRequest,
                -1,
                floorDistance,
                "Asansör 2",
                waitTimeSeconds,
                _passengerCount2,
                "PickedUp"
            );

            AddStatusMessage($"[Asansör 2] Kat {_currentFloor2}: Yolcu bindi (Bekleme: {waitTimeSeconds}s) | Doluluk: {Elevator2LoadStatus} ({Elevator2LoadPercentage})");

            // Sayacı güncelle
            if (_floorCallCounts.ContainsKey(_currentFloor2))
            {
                _floorCallCounts[_currentFloor2] = Math.Max(0, _floorCallCounts[_currentFloor2] - 1);
                if (_floorCallCounts[_currentFloor2] == 0)
                {
                    _floorCallCounts.Remove(_currentFloor2);
                    _floorAssignedElevator.Remove(_currentFloor2);
                }
            }

            // Hedef kat seçimi için paneli aç
            IsInnerPanelOpen2 = true;

            int waitCount = 0;
            while (request.DestinationFloor == -1 && waitCount < 300)
            {
                await Task.Delay(100);
                waitCount++;
            }

            // Hedef kat seçildiyse kaydet; seçilmediyse yolcuyu indir
            if (request.DestinationFloor != -1)
            {
                _destinationFloors2.Add(request.DestinationFloor);
            }
            else
            {
                // Süre doldu, yolcu kat seçmedi → asansörden at
                request.Status = RequestStatus.Completed;
                PassengerCount2--;
                AddStatusMessage($"[Asansör 2] Kat {_currentFloor2}: Yolcu hedef seçmedi, asansörden çıkarıldı!");
            }

            IsInnerPanelOpen2 = false;

            ElevatorStateDisplay2 = "Kapı Kapanıyor";
            await Task.Delay(TimeSpan.FromSeconds(1.0));

            _elevator2.State = Models.ElevatorState.DoorClosing;
            await AnimateDoor2(1.0, 0.0, ElevatorModel.DoorOperationTime);

            if (request.DestinationFloor != -1 && !_isProcessingRequests2)
            {
                await ProcessRequests2();
            }
        }

        private async Task ProcessRequests2()
        {
            int operationVersion = _operationVersion;
            _isProcessingRequests2 = true;

            while (_pendingRequests2.Any(r => r.Status != RequestStatus.Completed) ||
                   _destinationFloors2.Count > 0)
            {
                if (ShouldCancelNormalOperation(operationVersion))
                    return;
                // First handle pickup/drop-off operations on the current floor.
                // This prevents direction calculation from calling Min/Max when the only stop is the current floor.
                bool currentHasDropOff2 = _destinationFloors2.Contains(_currentFloor2);
                var currentPickupRequests2 = _pendingRequests2
                    .Where(r => r.PickupFloor == _currentFloor2 && r.Status == RequestStatus.Pending)
                    .ToList();

                if (currentHasDropOff2 || currentPickupRequests2.Any())
                {
                    await HandleStopOperations2(_currentFloor2, currentHasDropOff2, currentPickupRequests2, operationVersion);
                    if (ShouldCancelNormalOperation(operationVersion))
                        return;
                    continue;
                }

                var direction = DetermineDirection2();

                if (direction == 0)
                {
                    _elevator2.State = Models.ElevatorState.Idle;
                    ElevatorStateDisplay2 = "Beklemede";
                    await Task.Delay(500);
                    continue;
                }

                var stopsInDirection = GetAllStopsInDirection2(direction);

                if (!stopsInDirection.Any())
                {
                    await Task.Delay(100);
                    continue;
                }

                var nextStop = stopsInDirection.First();

                _elevator2.State = direction > 0
                    ? Models.ElevatorState.MovingUp
                    : Models.ElevatorState.MovingDown;
                ElevatorStateDisplay2 = direction > 0 ? "Yukarı Gidiyor" : "Aşağı Gidiyor";
                _lastDirection2 = direction; // yön hafızasını güncelle

                // Ağırlık bazlı hız ayarı
                double travelTime = CalculateFloorTravelTime(_passengerCount2);
                await Task.Delay(TimeSpan.FromSeconds(travelTime));

                if (ShouldCancelNormalOperation(operationVersion))
                    return;

                if (direction > 0)
                {
                    _elevator2.CurrentFloor++;
                    _elevator2TotalDistance++;
                }
                else
                {
                    _elevator2.CurrentFloor--;
                    _elevator2TotalDistance++;
                }

                CurrentFloor2 = _elevator2.CurrentFloor;

                if (_elevator2.CurrentFloor == nextStop)
                {
                    bool hasDropOff = _destinationFloors2.Contains(nextStop);
                    var pickupRequests = _pendingRequests2
                        .Where(r => r.PickupFloor == nextStop && r.Status == RequestStatus.Pending)
                        .ToList();

                    if (hasDropOff || pickupRequests.Any())
                    {
                        await HandleStopOperations2(nextStop, hasDropOff, pickupRequests, operationVersion);
                        if (ShouldCancelNormalOperation(operationVersion))
                            return;
                    }
                }
            }

            if (ShouldCancelNormalOperation(operationVersion))
                return;

            _isProcessingRequests2 = false;
            _elevator2.State = Models.ElevatorState.Idle;
            ElevatorStateDisplay2 = "Beklemede";
            AddStatusMessage("[Asansör 2] Tüm görevler tamamlandı; ML hazır bekleme kontrolü yeniden çalıştırılıyor.");
            ParkSingleIdleElevatorAtMlFloor();
        }

        private List<int> GetAllStopsInDirection2(int direction)
        {
            var stops = new HashSet<int>();

            if (direction > 0)
            {
                foreach (var floor in _destinationFloors2.Where(f => f > _currentFloor2))
                {
                    stops.Add(floor);
                }

                foreach (var request in _pendingRequests2.Where(r => r.Status == RequestStatus.Pending && r.PickupFloor > _currentFloor2))
                {
                    stops.Add(request.PickupFloor);
                }

                return stops.OrderBy(f => f).ToList();
            }
            else if (direction < 0)
            {
                foreach (var floor in _destinationFloors2.Where(f => f < _currentFloor2))
                {
                    stops.Add(floor);
                }

                foreach (var request in _pendingRequests2.Where(r => r.Status == RequestStatus.Pending && r.PickupFloor < _currentFloor2))
                {
                    stops.Add(request.PickupFloor);
                }

                return stops.OrderByDescending(f => f).ToList();
            }

            return new List<int>();
        }

        private int DetermineDirection2()
        {
            // LOOK Algoritması: drop-off + pending pickup katlarını tek kümede toplar.
            // _lastDirection2 ile yön hafızası korunur (kapı açılıp kapandıktan sonra da).
            var allStops2 = new HashSet<int>();
            foreach (var f in _destinationFloors2)
                allStops2.Add(f);
            foreach (var r in _pendingRequests2.Where(r => r.Status == RequestStatus.Pending))
                allStops2.Add(r.PickupFloor);

            if (!allStops2.Any())
            {
                _lastDirection2 = 0;
                return 0;
            }

            bool hasUp2   = allStops2.Any(f => f > _currentFloor2);
            bool hasDown2 = allStops2.Any(f => f < _currentFloor2);

            // Mevcut yönde (hafızadan) durak varsa devam et
            if (_lastDirection2 == 1  && hasUp2)   return  1;
            if (_lastDirection2 == -1 && hasDown2) return -1;

            // Hafıza tükendi veya 0 — state'e bak
            if (_elevator2.State == Models.ElevatorState.MovingUp   && hasUp2)   return  1;
            if (_elevator2.State == Models.ElevatorState.MovingDown && hasDown2) return -1;

            // Tek yönde durak varsa
            if (hasUp2   && !hasDown2) return  1;
            if (hasDown2 && !hasUp2)   return -1;

            // Mevcut kat dışında durak yoksa bekle.
            if (!hasUp2 && !hasDown2) return 0;

            // Her iki yanda da durak var → en yakın tarafa git
            int closestUp2   = allStops2.Where(f => f > _currentFloor2).Min();
            int closestDown2 = allStops2.Where(f => f < _currentFloor2).Max();
            return (closestUp2 - _currentFloor2) <= (_currentFloor2 - closestDown2) ? 1 : -1;
        }

        private async Task HandleStopOperations2(int floor, bool hasDropOff, List<PassengerRequest> pickupRequests, int operationVersion)
        {
            if (ShouldCancelNormalOperation(operationVersion)) return;

            _elevator2.State = Models.ElevatorState.DoorOpening;
            ElevatorStateDisplay2 = "Kapı Açılıyor";
            await AnimateDoor2(0.0, 1.0, ElevatorModel.DoorOperationTime);
            if (ShouldCancelNormalOperation(operationVersion)) return;

            if (hasDropOff)
            {
                _elevator2.State = Models.ElevatorState.WaitingForPassenger;
                ElevatorStateDisplay2 = "Yolcu İniyor";
                await Task.Delay(TimeSpan.FromSeconds(ElevatorModel.WaitingTime));
                if (ShouldCancelNormalOperation(operationVersion)) return;

                var completedRequests = _pendingRequests2
                    .Where(r => r.Status == RequestStatus.PickedUp && r.DestinationFloor == floor)
                    .ToList();

                foreach (var req in completedRequests)
                {
                    req.Status = RequestStatus.Completed;
                    PassengerCount2--;

                    var totalTravelTime = (int)(DateTime.Now - req.RequestTime).TotalSeconds;
                    int floorDistance = Math.Abs(req.DestinationFloor - req.PickupFloor);

                    _mlDataCollector.RecordRequest(
                        CurrentSimulationTime,
                        req.PickupFloor,
                        req.ElevatorFloorAtRequest,
                        req.DestinationFloor,
                        floorDistance,
                        "Asansör 2",
                        totalTravelTime,
                        _passengerCount2,
                        "Completed"
                    );

                    AddStatusMessage($"[Asansör 2] Kat {floor}: Yolcu indi (Toplam süre: {totalTravelTime} saniye, Mesafe: {floorDistance} kat)");
                }

                _destinationFloors2.Remove(floor);
            }

            // Drop-off sırasında aynı kattan yeni çağrı geldiyse listeyi tekrar oku.
            // Böylece kapı kapanmadan önce yeni yolcu da aynı durakta alınabilir.
            pickupRequests = _pendingRequests2
                .Where(r => r.PickupFloor == floor && r.Status == RequestStatus.Pending)
                .ToList();

            if (pickupRequests.Any() && _passengerCount2 < MaxCapacity)
            {
                int waitingCallsAtFloor = _floorCallCounts.TryGetValue(floor, out int callsAtFloor) ? callsAtFloor : pickupRequests.Count;
                AddStatusMessage($"[Asansör 2] Kat {floor}: {waitingCallsAtFloor} çağrı algılandı, {pickupRequests.Count} yolcu alınacak");

                _elevator2.State = Models.ElevatorState.WaitingForPassenger;
                ElevatorStateDisplay2 = "Yolcu Biniyor";
                await Task.Delay(TimeSpan.FromSeconds(ElevatorModel.WaitingTime));
                if (ShouldCancelNormalOperation(operationVersion)) return;

                int pickupCount = 0;
                int remainingPassengers = 0;

                // Önce tüm yolcuları bin
                foreach (var request in pickupRequests)
                {
                    if (_passengerCount2 >= MaxCapacity)
                    {
                        remainingPassengers++;
                        AddStatusMessage($"[Asansör 2] Kat {floor}: Kapasite dolu, yolcu alınamadı");
                        continue;
                    }

                    request.Status = RequestStatus.PickedUp;
                    PassengerCount2++;
                    pickupCount++;

                    var waitTimeSeconds = (int)(DateTime.Now - request.RequestTime).TotalSeconds;
                    request.WaitTimeSeconds = waitTimeSeconds;

                    int floorDistance = Math.Abs(request.PickupFloor - request.ElevatorFloorAtRequest);

                    _mlDataCollector.RecordRequest(
                        CurrentSimulationTime,
                        request.PickupFloor,
                        request.ElevatorFloorAtRequest,
                        -1,
                        floorDistance,
                        "Asansör 2",
                        waitTimeSeconds,
                        _passengerCount2,
                        "PickedUp"
                    );

                    AddStatusMessage($"[Asansör 2] Kat {floor}: Yolcu bindi (Bekleme: {waitTimeSeconds}s) | Doluluk: {Elevator2LoadStatus} ({Elevator2LoadPercentage})");
                }

                // Şimdi TÜM yolcular için hedef kat seçimini bekle
                IsInnerPanelOpen2 = true;

                var pickedUpPassengers = pickupRequests.Where(r => r.Status == RequestStatus.PickedUp).ToList();
                ApplyQueuedRemoteDestinationsForElevator2(pickedUpPassengers);

                if (pickedUpPassengers.Any())
                {
                    Elevator2WaitingPassengers = pickedUpPassengers.Count;
                    AddStatusMessage($"[Asansör 2] Kat {floor}: {pickedUpPassengers.Count} yolcu hedef kat seçiyor...");

                    int maxWaitCount = 300; // 30 saniye toplam
                    int waitCount = 0;

                    // Tüm yolcular hedef katlarını seçene kadar bekle
                    while (pickedUpPassengers.Any(r => r.DestinationFloor == -1) && waitCount < maxWaitCount)
                    {
                        await Task.Delay(100);
                        if (ShouldCancelNormalOperation(operationVersion)) return;
                        waitCount++;

                        // Progress güncelle (kaç kişi seçti)
                        int selectedCount = pickedUpPassengers.Count(r => r.DestinationFloor != -1);
                        Elevator2WaitingPassengers = pickedUpPassengers.Count - selectedCount;
                    }

                    // Hedef katlarını seçenleri kaydet; seçmeyenleri asansörden at
                    foreach (var passenger in pickedUpPassengers)
                    {
                        if (passenger.DestinationFloor != -1)
                        {
                            _destinationFloors2.Add(passenger.DestinationFloor);
                        }
                        else
                        {
                            // Süre doldu, yolcu kat seçmedi → asansörden at
                            passenger.Status = RequestStatus.Completed;
                            PassengerCount2--;
                            AddStatusMessage($"[Asansör 2] Kat {floor}: Yolcu hedef seçmedi, asansörden çıkarıldı!");
                        }
                    }
                }

                Elevator2WaitingPassengers = 0;
                IsInnerPanelOpen2 = false;

                // Bu kattan alınan yolcu sayısı kadar sayacı azalt
                if (_floorCallCounts.ContainsKey(floor))
                {
                    _floorCallCounts[floor] = Math.Max(0, _floorCallCounts[floor] - pickupCount);
                    if (_floorCallCounts[floor] == 0)
                    {
                        _floorCallCounts.Remove(floor);
                        _floorAssignedElevator.Remove(floor);
                    }
                }

                // Eğer kapasite doldu ve hala bekleyen yolcular varsa, Asansör 1'i çağır
                if (remainingPassengers > 0 && !_isProcessingRequests)
                {
                    // Bekleyen istekleri Asansör 1'e aktar
                    var unhandledRequests = pickupRequests.Where(r => r.Status == RequestStatus.Pending).ToList();
                    if (unhandledRequests.Any())
                    {
                        AddStatusMessage($"[Asansör 2] Kat {floor}: {remainingPassengers} yolcu için Asansör 1 çağrılıyor");

                        // Asansör 1'in bu kata gönderilmediğinden emin ol
                        bool elevator1AlreadyAssigned = _pendingRequests.Any(r =>
                            r.PickupFloor == floor && r.Status == RequestStatus.Pending);

                        if (!elevator1AlreadyAssigned)
                        {
                            // İlk bekleyen isteği Asansör 1'e aktar
                            var firstUnhandled = unhandledRequests.First();
                            firstUnhandled.Status = RequestStatus.Pending; // Reset status
                            _pendingRequests2.Remove(firstUnhandled);
                            _pendingRequests.Add(firstUnhandled);

                            // Asansör 1'in işlemeye başlamasını tetikle
                            if (!_isProcessingRequests)
                            {
                                _ = ProcessRequests();
                            }
                        }
                    }
                }
            }

            ElevatorStateDisplay2 = "Kapı Kapanıyor";
            await Task.Delay(TimeSpan.FromSeconds(1.0));
            if (ShouldCancelNormalOperation(operationVersion)) return;

            _elevator2.State = Models.ElevatorState.DoorClosing;
            await AnimateDoor2(1.0, 0.0, ElevatorModel.DoorOperationTime);
        }

        private async Task AnimateDoor2(double from, double to, double durationSeconds)
        {
            int steps = 20;
            double increment = (to - from) / steps;
            double delay = (durationSeconds * 1000) / steps;

            for (int i = 0; i < steps; i++)
            {
                DoorOpenAmount2 = from + (increment * i);
                await Task.Delay((int)delay);
            }

            DoorOpenAmount2 = to;
        }

        // ==================== TIMER ====================

        private void Timer_Tick(object? sender, EventArgs e)
        {
            if (_isSimulationRunning)
            {
                var elapsed = DateTime.Now - _simulationStartTime;
                TotalTime = elapsed.ToString(@"hh\:mm\:ss");

                // Saatlik park kontrolü
                int currentHour = CurrentSimulationTime.Hours;
                if (currentHour != _lastCheckedHour)
                {
                    CalculateBestFloor();
                }
                else if (DateTime.Now - _lastMlStandbyCheck >= _mlStandbyCheckInterval)
                {
                    _lastMlStandbyCheck = DateTime.Now;
                    ParkSingleIdleElevatorAtMlFloor();
                }

                // Enerji tasarrufu kontrolü
                CheckEnergyModeAndPark();

                // Uzun bekleyen yolcuları kontrol et (her saniye)
                if (elapsed.Milliseconds % 1000 < 100)
                {
                    CheckLongWaitingPassengers();
                }
            }
        }

        /// <summary>
        /// Boşta kalan asansörleri enerji tasarrufu için zemin kata gönderir
        /// </summary>
        private void CheckEnergyModeAndPark()
        {
            // ML hazır bekleme asansörü yoğun katta bekliyorsa zemin kata gönderilmez.
            bool elevator1IsMlStandby = _elevator.State == Models.ElevatorState.Idle && !_isProcessingRequests &&
                                        _passengerCount == 0 && _currentFloor == TargetFloor &&
                                        !_pendingRequests.Any(r => r.Status != RequestStatus.Completed);
            bool elevator2IsMlStandby = _elevator2.State == Models.ElevatorState.Idle && !_isProcessingRequests2 &&
                                        _passengerCount2 == 0 && _currentFloor2 == TargetFloor &&
                                        !_pendingRequests2.Any(r => r.Status != RequestStatus.Completed);

            // Asansör 1 kontrolü
            if (_elevator.State == Models.ElevatorState.Idle && !_isProcessingRequests && !_elevator1IsParking && !elevator1IsMlStandby)
            {
                if (_elevator1IdleStartTime == null)
                {
                    _elevator1IdleStartTime = DateTime.Now;
                }
                else
                {
                    var idleDuration = DateTime.Now - _elevator1IdleStartTime.Value;
                    if (idleDuration >= _idleTimeBeforeParking && _currentFloor != ParkingFloor)
                    {
                        AddStatusMessage($"🔋 [Asansör 1] ML hazır beklemede değil ve {(int)idleDuration.TotalSeconds}s boşta; enerji parkı için zemin kata dönüyor.");
                        _ = ParkElevator(1);
                        _elevator1IdleStartTime = null;
                    }
                }
            }
            else
            {
                _elevator1IdleStartTime = null;
            }

            // Asansör 2 kontrolü
            if (_elevator2.State == Models.ElevatorState.Idle && !_isProcessingRequests2 && !_elevator2IsParking && !elevator2IsMlStandby)
            {
                if (_elevator2IdleStartTime == null)
                {
                    _elevator2IdleStartTime = DateTime.Now;
                }
                else
                {
                    var idleDuration = DateTime.Now - _elevator2IdleStartTime.Value;
                    if (idleDuration >= _idleTimeBeforeParking && _currentFloor2 != ParkingFloor)
                    {
                        AddStatusMessage($"🔋 [Asansör 2] ML hazır beklemede değil ve {(int)idleDuration.TotalSeconds}s boşta; enerji parkı için zemin kata dönüyor.");
                        _ = ParkElevator(2);
                        _elevator2IdleStartTime = null;
                    }
                }
            }
            else
            {
                _elevator2IdleStartTime = null;
            }
        }

        /// <summary>
        /// Asansörü zemin kata park eder (enerji tasarrufu)
        /// </summary>
        private async Task ParkElevator(int elevatorNumber)
        {
            if (_isEmergencyActive || !_isSimulationRunning) return;
            int operationVersion = _operationVersion;

            if (elevatorNumber == 1)
            {
                if (_currentFloor == ParkingFloor || _isProcessingRequests)
                    return;

                _elevator.State = _currentFloor > ParkingFloor
                    ? Models.ElevatorState.MovingDown
                    : Models.ElevatorState.MovingUp;
                ElevatorStateDisplay = "Park Modunda";

                while (_currentFloor != ParkingFloor)
                {
                    // Eğer yeni bir çağrı gelirse park işlemini iptal et
                    if (ShouldCancelNormalOperation(operationVersion) || _pendingRequests.Any() || _isProcessingRequests)
                    {
                        AddStatusMessage($"🔋 [Asansör 1] Enerji parkı iptal edildi; yeni çağrı/işlem önceliğe alındı.");
                        if (!ShouldCancelNormalOperation(operationVersion))
                        {
                            _elevator.State = Models.ElevatorState.Idle;
                            ElevatorStateDisplay = "Beklemede";
                        }
                        return;
                    }

                    await Task.Delay(TimeSpan.FromSeconds(ElevatorModel.FloorTravelTime));
                    if (ShouldCancelNormalOperation(operationVersion)) return;

                    if (_currentFloor > ParkingFloor)
                    {
                        _elevator.CurrentFloor--;
                    }
                    else
                    {
                        _elevator.CurrentFloor++;
                    }

                    CurrentFloor = _elevator.CurrentFloor;
                }

                _elevator.State = Models.ElevatorState.Idle;
                ElevatorStateDisplay = "Enerji Parkı - Zemin Kat";
                AddStatusMessage($"🔋 [Asansör 1] enerji parkı tamamlandı; zemin katta bekliyor.");
            }
            else if (elevatorNumber == 2)
            {
                if (_currentFloor2 == ParkingFloor || _isProcessingRequests2)
                    return;

                _elevator2.State = _currentFloor2 > ParkingFloor
                    ? Models.ElevatorState.MovingDown
                    : Models.ElevatorState.MovingUp;
                ElevatorStateDisplay2 = "Park Modunda";

                while (_currentFloor2 != ParkingFloor)
                {
                    // Eğer yeni bir çağrı gelirse park işlemini iptal et
                    if (ShouldCancelNormalOperation(operationVersion) || _pendingRequests2.Any() || _isProcessingRequests2)
                    {
                        AddStatusMessage($"🔋 [Asansör 2] Enerji parkı iptal edildi; yeni çağrı/işlem önceliğe alındı.");
                        if (!ShouldCancelNormalOperation(operationVersion))
                        {
                            _elevator2.State = Models.ElevatorState.Idle;
                            ElevatorStateDisplay2 = "Beklemede";
                        }
                        return;
                    }

                    await Task.Delay(TimeSpan.FromSeconds(ElevatorModel.FloorTravelTime));
                    if (ShouldCancelNormalOperation(operationVersion)) return;

                    if (_currentFloor2 > ParkingFloor)
                    {
                        _elevator2.CurrentFloor--;
                    }
                    else
                    {
                        _elevator2.CurrentFloor++;
                    }

                    CurrentFloor2 = _elevator2.CurrentFloor;
                }

                _elevator2.State = Models.ElevatorState.Idle;
                ElevatorStateDisplay2 = "Enerji Parkı - Zemin Kat";
                AddStatusMessage($"🔋 [Asansör 2] enerji parkı tamamlandı; zemin katta bekliyor.");
            }
        }

        // ==================== EMERGENCY STOP ====================

        /// <summary>
        /// Acil durum - Tüm asansörleri durdur ve zemin kata gönder
        /// </summary>
        private async Task ExecuteEmergencyStop()
        {
            if (_isEmergencyActive)
                return;

            _isEmergencyActive = true;
            _operationVersion++; // Önceden başlamış tüm normal hareket/ML/park işlemlerini geçersiz kıl.

            AddStatusMessage("🚨 ACİL DURUM AKTİF! Eski hareketler iptal edildi, yeni çağrılar durduruldu; asansörler güvenli şekilde zemine alınıyor.");

            int startFloor1 = _currentFloor;
            int startFloor2 = _currentFloor2;
            int startPassenger1 = _passengerCount;
            int startPassenger2 = _passengerCount2;
            int totalPassengers = startPassenger1 + startPassenger2;
            int elevator1Distance = Math.Abs(startFloor1);
            int elevator2Distance = Math.Abs(startFloor2);

            _mlDataCollector.RecordRequest(
                CurrentSimulationTime,
                startFloor1,
                startFloor1,
                0,
                elevator1Distance,
                "ACİL DURUM - Asansör 1",
                0,
                startPassenger1,
                $"Emergency_Triggered_Floor{startFloor1}_Passengers{startPassenger1}",
                "Emergency"
            );

            _mlDataCollector.RecordRequest(
                CurrentSimulationTime,
                startFloor2,
                startFloor2,
                0,
                elevator2Distance,
                "ACİL DURUM - Asansör 2",
                0,
                startPassenger2,
                $"Emergency_Triggered_Floor{startFloor2}_Passengers{startPassenger2}",
                "Emergency"
            );

            AddStatusMessage($"📊 ML kaydı: acil başlangıç alındı. Toplam yolcu: {totalPassengers}, A1 başlangıç: {startFloor1}. kat, A2 başlangıç: {startFloor2}. kat.");

            _isSimulationRunning = false;

            // Tüm aktif/bekleyen işleri temizle.
            _pendingRequests.Clear();
            _pendingRequests2.Clear();
            _destinationFloors.Clear();
            _destinationFloors2.Clear();
            _floorCallCounts.Clear();
            _floorAssignedElevator.Clear();
            _remoteDestinationQueue1.Clear();
            _remoteDestinationQueue2.Clear();
            LastAssignedElevator = 0;
            LastAssignedPickupFloor = -1;

            IsInnerPanelOpen = false;
            IsInnerPanelOpen2 = false;
            Elevator1WaitingPassengers = 0;
            Elevator2WaitingPassengers = 0;

            _isProcessingRequests = false;
            _isProcessingRequests2 = false;
            _elevator1IsParking = false;
            _elevator2IsParking = false;
            _lastDirection1 = 0;
            _lastDirection2 = 0;
            _elevator1IdleStartTime = null;
            _elevator2IdleStartTime = null;

            ElevatorStateDisplay = "Acil Mod - Zemine İniyor";
            ElevatorStateDisplay2 = "Acil Mod - Zemine İniyor";

            var emergencyStartTime = DateTime.Now;
            await Task.WhenAll(
                EmergencyMoveToGroundFloor(_elevator, 1),
                EmergencyMoveToGroundFloor(_elevator2, 2)
            );
            var emergencyDuration = (int)(DateTime.Now - emergencyStartTime).TotalSeconds;

            // Acil durum sonunda state, kat, kapı, yolcu ve işlem bayraklarını kesin olarak temizle.
            ResetElevator1ToIdleAtGround();
            ResetElevator2ToIdleAtGround();

            _mlDataCollector.RecordRequest(
                CurrentSimulationTime,
                startFloor1,
                startFloor1,
                0,
                elevator1Distance,
                "ACİL DURUM - Asansör 1",
                emergencyDuration,
                0,
                $"Emergency_Completed_Duration{emergencyDuration}s",
                "Emergency"
            );

            _mlDataCollector.RecordRequest(
                CurrentSimulationTime,
                startFloor2,
                startFloor2,
                0,
                elevator2Distance,
                "ACİL DURUM - Asansör 2",
                emergencyDuration,
                0,
                $"Emergency_Completed_Duration{emergencyDuration}s",
                "Emergency"
            );

            AddStatusMessage($"✅ Acil durum tamamlandı ({emergencyDuration}s). İki asansör 0. katta, kapılar kapalı, yolcu sayıları sıfır ve durum Idle.");
            AddStatusMessage($"📊 ML kaydı: acil bitiş alındı. Süre: {emergencyDuration}s; acil veriler talep yoğunluğu modeline dahil edilmeyecek.");

            await Task.Delay(2000);

            _isEmergencyActive = false;
            _isSimulationRunning = true;
            AddStatusMessage("✅ Sistem normale döndü. ML yoğun kat yeniden hesaplandı ve uygun tek asansör hazır bekleme için kontrol edildi.");

            // Acil durumdan sonra ML hazır bekleme'ı temiz state üzerinden tekrar başlat.
            CalculateBestFloor();
            ParkSingleIdleElevatorAtMlFloor(true);
        }

        /// <summary>
        /// Tek bir asansörü acil durumda zemin kata indir
        /// </summary>
        private async Task EmergencyMoveToGroundFloor(ElevatorModel elevator, int elevatorNumber)
        {
            int currentFloor = elevatorNumber == 1 ? CurrentFloor : CurrentFloor2;

            // Kapıları gerçek mevcut açıklık değerinden kapat.
            if (elevatorNumber == 1)
            {
                _elevator.State = Models.ElevatorState.DoorClosing;
                await AnimateDoor(DoorOpenAmount, 0.0, ElevatorModel.DoorOperationTime);
            }
            else
            {
                _elevator2.State = Models.ElevatorState.DoorClosing;
                await AnimateDoor2(DoorOpenAmount2, 0.0, ElevatorModel.DoorOperationTime);
            }

            // Zemin kata kadar in. Zaten zemindeyse bu döngü atlanır ama yolcu temizleme yine yapılır.
            while (currentFloor > 0)
            {
                await Task.Delay(500);
                currentFloor--;

                if (elevatorNumber == 1)
                {
                    CurrentFloor = currentFloor;
                    _elevator.CurrentFloor = currentFloor;
                    _elevator.State = Models.ElevatorState.MovingDown;
                }
                else
                {
                    CurrentFloor2 = currentFloor;
                    _elevator2.CurrentFloor = currentFloor;
                    _elevator2.State = Models.ElevatorState.MovingDown;
                }
            }

            // Kapıları aç ve yolcuları boşalt. Bu kısım asansör zaten 0. kattaysa da çalışır.
            if (elevatorNumber == 1)
            {
                _elevator.State = Models.ElevatorState.DoorOpening;
                await AnimateDoor(0.0, 1.0, ElevatorModel.DoorOperationTime);
                PassengerCount = 0;
            }
            else
            {
                _elevator2.State = Models.ElevatorState.DoorOpening;
                await AnimateDoor2(0.0, 1.0, ElevatorModel.DoorOperationTime);
                PassengerCount2 = 0;
            }

            await Task.Delay(1000);

            // Kapıları kapat ve iç state'i Idle yap.
            if (elevatorNumber == 1)
            {
                _elevator.State = Models.ElevatorState.DoorClosing;
                await AnimateDoor(1.0, 0.0, ElevatorModel.DoorOperationTime);
                _elevator.State = Models.ElevatorState.Idle;
            }
            else
            {
                _elevator2.State = Models.ElevatorState.DoorClosing;
                await AnimateDoor2(1.0, 0.0, ElevatorModel.DoorOperationTime);
                _elevator2.State = Models.ElevatorState.Idle;
            }
        }

        /// <summary>
        /// Dashboard için simülasyon metriklerini hesaplar.
        /// </summary>
        public Models.PerformanceMetrics GetPerformanceMetrics()
        {
            return _mlDataCollector.ComputeMetrics();
        }
    }
}
