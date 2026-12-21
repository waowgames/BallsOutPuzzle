# Booster UI yeniden tasarımı

Codex (ChatGPT login, gpt-image) ile üretildi, aynı dosya adları ve GUID'lerle `Assets/ART/UI/HUD/` altına yazıldı.

| Sprite | Eski | Yeni | Kullanım |
|---|---|---|---|
| BoosterActive.png | 222x214 | 444x428 | Açık booster çerçevesi |
| BoosterLocked.png | 222x214 | 444x428 | Kilitli booster çerçevesi |
| IconLock.png | 132x150 | 264x300 | Kilitli booster kilidi |
| IconFreeze / IconHammer | 170 | 340 | Booster ikonları (+ satın alma popup'ı) |
| IconFill / IconMagnet | 256 | 512 | Booster ikonları (+ satın alma popup'ı) |
| Badge.png | 80 | 160 | Kırmızı adet rozeti (sayı kodla yazılıyor) |
| PlusBadge.png | 80 | 160 | Yeşil "+" rozeti (+ prefab'daki yazı) |

Öncesi/sonrası: `booster_before_after.png`, tam ekran: `after_hud.png`.
Ham çıktılar ve promptlar: `ArtSource/ui-gen/raw/` (`frames.txt`, `icons.txt`, `badges.txt`).
PlusBadge, kırmızı rozetin renk kaydırılmış hali (aynı aile, "+" prefab metninden geliyor).
