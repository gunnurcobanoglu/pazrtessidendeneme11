EMERGENCY + ML STANDBY FIX
==========================

Bu güncel sürümde MainViewModel.cs üzerinde aşağıdaki düzeltmeler yapıldı:

1) Acil durum bayrağı eklendi:
   - _isEmergencyActive
   - Acil durum aktifken yeni kat çağrısı ve hedef kat komutu engellenir.
   - EmergencyStopCommand tekrar tekrar tetiklenmez.

2) Async işlem geçersizleştirme eklendi:
   - _operationVersion
   - Acil durum başladığında artırılır.
   - Acil durumdan önce başlamış normal hareket, ML park ve enerji park işlemleri geri döndüğünde state'i bozamaz.

3) Acil durum sonrası kesin reset eklendi:
   - Her iki asansör de 0. kata alınır.
   - İç state kesin olarak Idle yapılır.
   - PassengerCount / PassengerCount2 sıfırlanır.
   - DoorOpenAmount / DoorOpenAmount2 kapalı duruma çekilir.
   - İç paneller, bekleyen yolcu sayaçları, yön hafızası ve idle timer'lar temizlenir.

4) Asansör zaten 0. kattaysa bile acil durumda yolcu temizleme çalışır:
   - Eski kod currentFloor == 0 durumunda direkt return ediyordu.
   - Yeni kodda kapı açma/boşaltma/kapatma ve Idle reset yine yapılır.

5) Acil durumdan sonra ML standby tekrar başlatılır:
   - CalculateBestFloor();
   - ParkSingleIdleElevatorAtMlFloor(true);

6) ML park hareketleri acil durumda iptal edilir:
   - ParkElevator1AtMlFloor ve ParkElevator2AtMlFloor içinde emergency/version kontrolleri eklendi.

7) Enerji park hareketleri acil durumda veya yeni çağrıda temiz iptal edilir:
   - ParkElevator içinde emergency/version kontrolleri eklendi.
   - İptal sırasında state gereksiz şekilde Moving/Park Modunda kalmaz.

8) Geçersiz kat çağrısı engellendi:
   - OnCallElevator içinde 0 <= floor < TotalFloors kontrolü eklendi.

9) Aynı kat kapasite kontrolü düzeltildi:
   - passengerCount + sameFloorPendingCount < MaxCapacity yerine <= MaxCapacity yapıldı.
   - Tam kapasiteye kadar yolcu alınabilir.

Not:
- Bu ortamda .NET SDK bulunmadığı için proje derlenerek test edilemedi.
- Kod statik olarak kontrol edildi ve brace/parantez dengesi doğrulandı.

MESSAGE BOX UPDATE
==================
- Status/message box metinleri güncellendi.
- Eski [ML Standby], [Remote App], [Same-Floor Batch] gibi mesajlar daha açıklayıcı Türkçe metinlerle değiştirildi.
- Acil durum mesajları artık yeni davranışı açıkça yazar: eski async görevler iptal edilir, çağrılar durdurulur, state Idle resetlenir ve ML standby yeniden kontrol edilir.
