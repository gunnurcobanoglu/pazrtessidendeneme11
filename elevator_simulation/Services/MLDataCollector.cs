using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Linq;
using elevator_simulation.Models;
using ClosedXML.Excel;

namespace elevator_simulation.Services
{
    /// <summary>
    /// Machine Learning için veri toplama servisi
    /// CSV ve Excel formatında eğitim verisi kaydeder
    /// </summary>
    public class MLDataCollector
    {
        private readonly string _csvFilePath;
        private readonly string _excelFilePath;
        private bool _headerWritten = false;
        private XLWorkbook? _workbook;
        private IXLWorksheet? _worksheet;
        private int _excelRowIndex = 2; // 1. satır header

        public MLDataCollector(string csvFilePath = "ml_training_data.csv", string excelFilePath = "ml_training_data.xlsx")
        {
            _csvFilePath = csvFilePath;
            _excelFilePath = excelFilePath;
            
            // CSV kontrolü
            if (File.Exists(_csvFilePath))
            {
                var firstLine = File.ReadLines(_csvFilePath).FirstOrDefault();
                
                // Eski format header'ı varsa dosyayı sil ve yeniden oluştur
                if (firstLine != null && 
                    (firstLine.Contains("SimulationTime") || firstLine.Contains("Hour,Minute,PickupFloor")))
                {
                    File.Delete(_csvFilePath);
                    WriteCSVHeader();
                }
                else if (firstLine != null && firstLine.Contains("Tarih,Saat") && firstLine.Contains("EventType"))
                {
                    _headerWritten = true;
                }
                else if (firstLine != null && firstLine.Contains("Tarih,Saat") && !firstLine.Contains("EventType"))
                {
                    // New schema adds EventType, so old data files are recreated for a clean run.
                    File.Delete(_csvFilePath);
                    WriteCSVHeader();
                }
                else
                {
                    WriteCSVHeader();
                }
            }
            else
            {
                WriteCSVHeader();
            }
            
            // Excel dosyası oluştur veya aç
            InitializeExcel();
        }

        private void InitializeExcel()
        {
            if (File.Exists(_excelFilePath))
            {
                try
                {
                    _workbook = new XLWorkbook(_excelFilePath);
                    _worksheet = _workbook.Worksheet(1);
                    if (_worksheet.Cell(1, 13).GetString() != "EventType")
                    {
                        _worksheet.Cell(1, 13).Value = "EventType";
                        _worksheet.Range("A1:M1").Style.Font.Bold = true;
                        _worksheet.Range("A1:M1").Style.Fill.BackgroundColor = XLColor.LightBlue;
                        SaveExcel();
                    }
                    _excelRowIndex = _worksheet.LastRowUsed()?.RowNumber() + 1 ?? 2;
                }
                catch
                {
                    // Dosya bozuksa yeniden oluştur
                    CreateNewExcelFile();
                }
            }
            else
            {
                CreateNewExcelFile();
            }
        }

        private void CreateNewExcelFile()
        {
            _workbook = new XLWorkbook();
            _worksheet = _workbook.Worksheets.Add("ML Verisi");

            // Header'ları yaz
            _worksheet.Cell(1, 1).Value = "Tarih";
            _worksheet.Cell(1, 2).Value = "Saat";
            _worksheet.Cell(1, 3).Value = "Saat (Tam)";
            _worksheet.Cell(1, 4).Value = "Dakika";
            _worksheet.Cell(1, 5).Value = "Çağrı Kat";
            _worksheet.Cell(1, 6).Value = "Asansör Kat";
            _worksheet.Cell(1, 7).Value = "Hedef Kat";
            _worksheet.Cell(1, 8).Value = "Kat Mesafesi";
            _worksheet.Cell(1, 9).Value = "Seçilen Asansör";
            _worksheet.Cell(1, 10).Value = "Bekleme (Saniye)";
            _worksheet.Cell(1, 11).Value = "Toplam Yolcu";
            _worksheet.Cell(1, 12).Value = "Asansör Durum";
            _worksheet.Cell(1, 13).Value = "EventType";

            // Header'ları formatla
            var headerRange = _worksheet.Range("A1:M1");
            headerRange.Style.Font.Bold = true;
            headerRange.Style.Fill.BackgroundColor = XLColor.LightBlue;
            headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            _excelRowIndex = 2;
            SaveExcel();
        }

        private void WriteCSVHeader()
        {
            var header = "Tarih,Saat,Saat_Tam,Dakika,Cagri_Kat,Asansor_Kat,Hedef_Kat,Kat_Mesafesi,Secilen_Asansor,Bekleme_Saniye,Toplam_Yolcu,Asansor_Durum,EventType";
            File.WriteAllText(_csvFilePath, header + Environment.NewLine, Encoding.UTF8);
            _headerWritten = true;
        }

        private string NormalizeEventType(string elevatorState, string? eventType = null)
        {
            if (!string.IsNullOrWhiteSpace(eventType))
                return eventType.Trim();

            if (string.IsNullOrWhiteSpace(elevatorState))
                return "CallCreated";

            if (elevatorState.Contains("PickedUp", System.StringComparison.OrdinalIgnoreCase))
                return "PickedUp";
            if (elevatorState.Contains("Completed", System.StringComparison.OrdinalIgnoreCase))
                return "Completed";
            if (elevatorState.Contains("Emergency", System.StringComparison.OrdinalIgnoreCase) ||
                elevatorState.Contains("ACİL", System.StringComparison.OrdinalIgnoreCase) ||
                elevatorState.Contains("ACIL", System.StringComparison.OrdinalIgnoreCase))
                return "Emergency";
            if (elevatorState.Contains("Park", System.StringComparison.OrdinalIgnoreCase))
                return "Parking";

            return "CallCreated";
        }

        /// <summary>
        /// ML veri kaydı oluştur - Hem CSV hem Excel'e yaz
        /// </summary>
        public void RecordRequest(
            TimeSpan simulationTime,
            int pickupFloor,
            int elevatorFloorAtRequest,
            int targetFloor,
            int floorDistance,
            string selectedElevator,
            int waitTimeSeconds,
            int totalPassengers,
            string elevatorState,
            string? eventType = null)
        {
            // CSV'ye kaydet
            if (!_headerWritten)
            {
                WriteCSVHeader();
            }

            var date = DateTime.Now.ToString("yyyy-MM-dd");
            var time = simulationTime.ToString(@"hh\:mm\:ss");
            eventType = NormalizeEventType(elevatorState, eventType);

            var line = $"{date},{time},{simulationTime.Hours},{simulationTime.Minutes}," +
                       $"{pickupFloor},{elevatorFloorAtRequest},{targetFloor},{floorDistance}," +
                       $"{selectedElevator},{waitTimeSeconds},{totalPassengers},{elevatorState},{eventType}";

            File.AppendAllText(_csvFilePath, line + Environment.NewLine, Encoding.UTF8);

            // Excel'e kaydet
            if (_worksheet != null)
            {
                _worksheet.Cell(_excelRowIndex, 1).Value = date;
                _worksheet.Cell(_excelRowIndex, 2).Value = time;
                _worksheet.Cell(_excelRowIndex, 3).Value = simulationTime.Hours;
                _worksheet.Cell(_excelRowIndex, 4).Value = simulationTime.Minutes;
                _worksheet.Cell(_excelRowIndex, 5).Value = pickupFloor;
                _worksheet.Cell(_excelRowIndex, 6).Value = elevatorFloorAtRequest;
                _worksheet.Cell(_excelRowIndex, 7).Value = targetFloor;
                _worksheet.Cell(_excelRowIndex, 8).Value = floorDistance;
                _worksheet.Cell(_excelRowIndex, 9).Value = selectedElevator;
                _worksheet.Cell(_excelRowIndex, 10).Value = waitTimeSeconds;
                _worksheet.Cell(_excelRowIndex, 11).Value = totalPassengers;
                _worksheet.Cell(_excelRowIndex, 12).Value = elevatorState;
                _worksheet.Cell(_excelRowIndex, 13).Value = eventType;

                // Satırları formatla (zebra striping)
                if (_excelRowIndex % 2 == 0)
                {
                    _worksheet.Range($"A{_excelRowIndex}:M{_excelRowIndex}").Style.Fill.BackgroundColor = XLColor.LightGray;
                }

                _excelRowIndex++;
                SaveExcel();
            }
        }

        private void SaveExcel()
        {
            try
            {
                _workbook?.SaveAs(_excelFilePath);
            }
            catch
            {
                // Dosya açıksa veya hata varsa sessizce geç
            }
        }

        /// <summary>
        /// Tüm veriyi temizle (yeni eğitim için)
        /// </summary>
        public void ClearData()
        {
            // CSV temizle
            if (File.Exists(_csvFilePath))
            {
                File.Delete(_csvFilePath);
            }
            _headerWritten = false;
            WriteCSVHeader();
            
            // Excel temizle
            if (File.Exists(_excelFilePath))
            {
                File.Delete(_excelFilePath);
            }
            CreateNewExcelFile();
        }

        /// <summary>
        /// Toplanan veri sayısını döndür
        /// </summary>
        public int GetRecordCount()
        {
            if (!File.Exists(_csvFilePath))
                return 0;

            var lines = File.ReadAllLines(_csvFilePath);
            return Math.Max(0, lines.Length - 1); // Header hariç
        }
        
        /// <summary>
        /// Toplanan ham veriden her saat icin en yogun kati hesaplar
        /// ve elevator_model (1).csv dosyasini gunceller.
        /// Sadece CallCreated olaylari talep yogunlugu icin kullanilir.
        /// </summary>
        public void RebuildParkingModel(string outputCsvPath)
        {
            if (!File.Exists(_csvFilePath)) return;

            var allLines = File.ReadAllLines(_csvFilePath, Encoding.UTF8);
            if (allLines.Length < 2) return;

            var hourFloorCounts = new Dictionary<int, Dictionary<int, int>>();

            foreach (var line in allLines.Skip(1))
            {
                var parts = line.Split(',');
                if (parts.Length < 12) continue;
                if (!int.TryParse(parts[2], out int hour)) continue;
                if (!int.TryParse(parts[4], out int floor)) continue;
                if (floor < 0) continue;

                string elevatorState = parts.Length > 11 ? parts[11] : string.Empty;
                string eventType = parts.Length > 12 ? parts[12] : NormalizeEventType(elevatorState);

                if (!eventType.Equals("CallCreated", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!hourFloorCounts.ContainsKey(hour))
                    hourFloorCounts[hour] = new Dictionary<int, int>();
                if (!hourFloorCounts[hour].ContainsKey(floor))
                    hourFloorCounts[hour][floor] = 0;
                hourFloorCounts[hour][floor]++;
            }

            var sb = new StringBuilder();
            sb.AppendLine("Hour,Floor,Count");

            for (int h = 0; h < 24; h++)
            {
                if (hourFloorCounts.TryGetValue(h, out var floorCounts) && floorCounts.Count > 0)
                {
                    int bestFloor = 0, bestCount = 0;
                    foreach (var kv in floorCounts)
                        if (kv.Value > bestCount) { bestCount = kv.Value; bestFloor = kv.Key; }
                    sb.AppendLine($"{h},{bestFloor},{bestCount}");
                }
                else
                {
                    sb.AppendLine($"{h},0,0");
                }
            }

            File.WriteAllText(outputCsvPath, sb.ToString(), Encoding.UTF8);
        }

        /// <summary>
        /// CSV'den Smart Elevator metriklerini okur ve FCFS baseline simule eder.
        /// EventType kullanarak CallCreated, PickedUp ve Completed kayitlarini ayirir.
        /// </summary>
        public PerformanceMetrics ComputeMetrics()
        {
            var metrics = new PerformanceMetrics();

            if (!File.Exists(_csvFilePath)) return metrics;

            var lines = File.ReadAllLines(_csvFilePath, Encoding.UTF8);
            if (lines.Length < 2) return metrics;

            var records = new List<(int hour, int pickup, int elevFlr, int target, int dist, int wait, string eventType)>();

            foreach (var line in lines.Skip(1))
            {
                var p = line.Split(',');
                if (p.Length < 12) continue;
                if (!int.TryParse(p[2],  out int hour))   continue;
                if (!int.TryParse(p[4],  out int pickup)) continue;
                if (!int.TryParse(p[5],  out int elevFlr)) continue;
                if (!int.TryParse(p[6],  out int target)) continue;
                if (!int.TryParse(p[7],  out int dist))   continue;
                if (!int.TryParse(p[9],  out int wait))   continue;

                string state = p.Length > 11 ? p[11] : string.Empty;
                string eventType = p.Length > 12 ? p[12] : NormalizeEventType(state);
                records.Add((hour, pickup, elevFlr, target, dist, wait, eventType));
            }

            if (records.Count == 0) return metrics;

            var callRecords = records
                .Where(r => r.eventType.Equals("CallCreated", System.StringComparison.OrdinalIgnoreCase))
                .ToList();
            var pickedRecords = records
                .Where(r => r.eventType.Equals("PickedUp", System.StringComparison.OrdinalIgnoreCase))
                .ToList();
            var completedRecords = records
                .Where(r => r.eventType.Equals("Completed", System.StringComparison.OrdinalIgnoreCase) && r.target >= 0)
                .ToList();

            var requestRecords = completedRecords.Count > 0 ? completedRecords : callRecords;
            if (requestRecords.Count == 0) return metrics;

            metrics.TotalRequests = requestRecords.Count;

            const double loadedEnergyPerFloor = 0.005;
            const double emptyEnergyPerFloor = 0.003;
            const double fcfsSecondsPerFloor = 2.5;
            const double fcfsDoorTime = 2.0;
            const double fcfsBoardingTime = 3.0;

            double smartEmptyEnergy = callRecords.Sum(r => r.dist * emptyEnergyPerFloor);
            double smartLoadedEnergy = completedRecords.Sum(r => Math.Abs(r.target - r.pickup) * loadedEnergyPerFloor);
            metrics.SmartTotalEnergy = Math.Round(smartEmptyEnergy + smartLoadedEnergy, 2);

            metrics.SmartAvgWaitTime = pickedRecords.Count > 0
                ? Math.Round(pickedRecords.Average(r => (double)r.wait), 2)
                : 0;

            metrics.SmartAvgJourneyTime = completedRecords.Count > 0
                ? Math.Round(completedRecords.Average(r => (double)r.wait), 2)
                : 0;

            var smartPeakWaits = pickedRecords
                .Where(r => (r.hour >= 7 && r.hour < 9) || (r.hour >= 17 && r.hour < 19))
                .Select(r => (double)r.wait)
                .ToList();
            metrics.SmartPeakWaitTime = smartPeakWaits.Count > 0
                ? Math.Round(smartPeakWaits.Average(), 2)
                : metrics.SmartAvgWaitTime;

            double fcfsEnergy = 0, fcfsTotalWait = 0, fcfsTotalJourney = 0;
            int fcfsCurFloor = 0;
            var fcfsPeakWaits = new List<double>();

            foreach (var r in requestRecords)
            {
                int toPickup = Math.Abs(fcfsCurFloor - r.pickup);
                int toTarget = Math.Abs(r.pickup - r.target);

                double waitSec = toPickup * fcfsSecondsPerFloor;
                double journeySec = fcfsDoorTime + fcfsBoardingTime +
                                    (toTarget * fcfsSecondsPerFloor) +
                                    fcfsBoardingTime + fcfsDoorTime;

                fcfsEnergy += (toPickup * emptyEnergyPerFloor) + (toTarget * loadedEnergyPerFloor);
                fcfsTotalWait += waitSec;
                fcfsTotalJourney += journeySec;
                fcfsCurFloor = r.target;

                if ((r.hour >= 7 && r.hour < 9) || (r.hour >= 17 && r.hour < 19))
                    fcfsPeakWaits.Add(waitSec);
            }

            metrics.FcfsTotalEnergy = Math.Round(fcfsEnergy, 2);
            metrics.FcfsAvgWaitTime = Math.Round(fcfsTotalWait / requestRecords.Count, 2);
            metrics.FcfsAvgJourneyTime = Math.Round(fcfsTotalJourney / requestRecords.Count, 2);
            metrics.FcfsPeakWaitTime = fcfsPeakWaits.Count > 0
                ? Math.Round(fcfsPeakWaits.Average(), 2)
                : metrics.FcfsAvgWaitTime;

            return metrics;
        }

        /// <summary>
        /// Kaynaklari temizle
        /// </summary>
        public void Dispose()
        {
            SaveExcel();
            _workbook?.Dispose();
        }
    }
}

