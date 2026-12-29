# Max Clean — Windows

Windows 10 (1903+) va Windows 11, 64-bit. Bitta `MaxClean.exe` (~0.3 MB), hech narsa oʻrnatish shart emas: tizimdagi .NET Framework 4.8 da ishlaydi.

| Sahifa | Nima qiladi |
|---|---|
| Aqlli tekshiruv | Diskni oʻlchaydi, keraksiz fayllarni topadi, bir bosishda tozalaydi |
| Nega toʻlgan? | Yashirin joy egallaganlarni sababi bilan koʻrsatadi: tiklash nuqtalari, gibernatsiya, WinSxS, yangilanish qoldiqlari, WSL/Docker disklari, eng katta papkalar |
| Tozalash | Vaqtinchalik fayllar, Windows Update, xatolik nusxalari, brauzer va ilova keshlari |
| Disk xaritasi | Papkalar hajmi boʻyicha ichkariga kirib koʻrish |
| Katta fayllar | 100 MB dan katta fayllar, Savatga yuborish |
| Ilovalar | Oʻrnatilgan dasturlar hajmi va oʻchirish |

## Xavfsizlik qoidalari

- Junction va symlink ichiga hech qachon kirilmaydi.
- Temp papkalari faqat 2 kundan eski va hech bir dastur ochib turmagan boʻlsa oʻchadi.
- Ochiq brauzer yoki ilovaning keshiga tegilmaydi. Parol, cookie va tarix hech qachon oʻchmaydi.
- Qoʻlda tanlangan fayllar Savatga ketadi; tizim, dastur va boshqa foydalanuvchi papkalarini tanlab boʻlmaydi.
- Savat va Windows.old avtomatik tanlanmaydi va alohida tasdiq soʻraydi.
- Har bir oʻchirish `%APPDATA%\Max Clean\history.log` ga yoziladi.

## Yigʻish

```bash
dotnet build windows -c Release
```

Linux, macOS yoki Windows'da .NET SDK 8+ yetarli. Sinovlar (`-p:SelfTest=true`) GitHub Actions'dagi Windows mashinasida ishlaydi; `--clean` bayrogʻi kompyuterni chinakam tozalaydi, uni oʻz kompyuteringizda ishlatmang.

## Hozircha yoʻq

Avtomatik yangilanish, tezlik va himoya boʻlimlari, dublikatlar, raqamli imzo (birinchi ochishda SmartScreen ogohlantirishi mumkin).
