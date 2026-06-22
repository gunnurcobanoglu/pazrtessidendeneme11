GUNCEL MESAJLAR V2
===================

Bu sürümde mesaj kutusunda ve sağ bilgi panelinde eski görünen metinler yeniden taranıp güncellendi.

Yapılan düzeltmeler:
- Başlangıç mesajı değiştirildi:
  [Sistem Güncel] Asansörler hazır. Acil durum reseti, uygulama çağrı kontrolü ve ML hazır bekleme aktif.
- Mesaj kutusu başlığı "Güncel Mesaj Geçmişi" yapıldı.
- Pencere başlığına "Guncel Mesajlar v2" eklendi. Böylece doğru sürümün açıldığı kolayca anlaşılır.
- Acil durum butonu alt yazısı "Güvenli Reset / Zemine Al" yapıldı.
- Mesajlarda kalan "standby" ifadeleri "hazır bekleme" olarak güncellendi.
- Eski "ML Standby" ekran durum yazıları "ML hazır bekleme" olarak değiştirildi.
- Eski "Zemin Katta - Beklemede" durum yazısı "Zemin kat - hazır bekleme" olarak değiştirildi.
- Kaynakta eski mesaj kalıp kalmadığı şu ifadelerle tarandı:
  ML Standby, Remote App, Same-Floor, Tüm istekler, [Sistem] Asansörler hazır.

Not:
Visual Studio eski derleme çıktısını kullanırsa mesajlar eski görünebilir. Bu nedenle projeyi açınca:
1) Build > Clean Solution
2) Build > Rebuild Solution
adımlarını çalıştırın.

Açılacak dosya:
asansor_guncel_clean/ElevatorSimulationLast-main/elevator_simulation.sln
