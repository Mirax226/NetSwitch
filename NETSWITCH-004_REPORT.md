# NETSWITCH-004 — گزارش رفع علت اصلی سوییچ FlClash و انتشار Stable 1.0

**نتیجهٔ انتشار:** `STABLE 1.0 ACCEPTED / DELIVERED`  
**نسخهٔ نهایی:** `1.0.0` (مبنای قبلی: `1.0.0-rc.2` · `885e57491cf8efebdf8e98c3ed5591544018fa93`)  
**محیط آزمون زنده:** Windows 11 Pro x64 روی رایانهٔ اصلی مالک با ۴ رابط فیزیکی فعال (`Ethernet 13`, `Wi-Fi 11`, `USB 10 / Ethernet 3`, `USB 8 / Ethernet 2`) و FlClash `0.9.6+2026121510` (`FlClashCore.exe`, TUN فعال + System Proxy `127.0.0.1:7890`).

## ۱. علت اصلی مشکل (Root Cause Analysis)

1. **تنظیمات مؤثر FlClash:** هستهٔ `FlClashCore.exe` (مبتنی بر Mihomo / `sing-tun`) با `tun.enable: true`، `auto-route: true`، `auto-detect-interface: true`، `strict-route: true`، `interface-name: ""` و `external-controller: ""` اجرا می‌شود و مسیرهای تقسیم‌شدهٔ غیر-RFC1918 (مانند `1.0.0.0/8` و `64.0.0.0/3`) را روی رابط مجازی `FlClash` (`ifIndex 38`) ثبت می‌کند (بدون مسیر پیش‌فرض `0.0.0.0/0`).
2. **چرا خروجی FlClash در RC2 روی USB شمارهٔ ۸ می‌ماند:** هستهٔ `FlClashCore` برای جلوگیری از Routing Loop سوکت‌های خروجی خود را با `IP_UNICAST_IF` به رابط فیزیکیِ منتخب می‌بندد و این رابط را بر اساس **`InterfaceMetric`** ویندوز (`MIB_IPINTERFACE_ROW.Metric`) تشخیص می‌دهد، نه صرفاً `RouteMetric` (`MIB_IPFORWARD_ROW2.Metric`). در RC2 فقط `RouteMetric` تغییر می‌کرد و `InterfaceMetric` رابط `8` همچنان کمترین مقدار (`25` در برابر `35/35/55`) باقی می‌ماند.
3. **چرا خود NetSwitch RC2 در حضور FlClash سوییچ را مسدود می‌کرد:** `Monitoring.Preferred` و `Dashboard.SwitchTo` و `Probes.VerifyDefault` مسیر عادی `GetBestRoute2` را می‌دیدند که به رابط مجازی `FlClash 38` می‌خورد؛ بنابراین `Overlay = true` سوییچ خودکار و دستی را متوقف می‌کرد.
4. **مقصدهای پیش‌فرض HTTPS و DNS:** در شبکهٔ فعلی، دو مقصد پیش‌فرض RC2 (`1.1.1.1` و `8.8.8.8`) پاسخ HTTPS نمی‌دادند و پرس‌وجوی مستقیم UDP DNS نیز پاسخی نمی‌گرفت. در `QualityWindow` عدم پاسخ DNS از قبل باعث `Offline` شدن نمی‌شد (`reachable = sample.Https > 0`)، ولی مقصدهای پیش‌فرض HTTPS نیازمند جایگزینی با چند ارائه‌دهندهٔ معتبر بودند.

## ۲. کمترین اصلاح پایدار (Smallest Reliable Fix)

- **تغییر بومی `InterfaceMetric` + `RouteMetric` در ویندوز (`Core/Routing.cs`, `App/WindowsNetwork.cs`, `Restore-Network.ps1`):** استفاده از `GetIpInterfaceEntry`/`SetIpInterfaceEntry` (با رعایت `SitePrefixLength = 0` در IPv4 و ثبت دقیق `UseAutomaticMetric` در offset 44) برای اولویت‌دهی واقعی رابط منتخب (`InterfaceMetric = 5`) و تنزل رابط‌های رقیب مدیریت‌شده، همراه با ژورنال بازیابی کامل (`OriginalInterfaces` / `PendingInterfaces`) و پشتیبانی بازیابی خودکار پس از وصل‌شدن مجدد رابط قطع‌شده.
- **سازگاری اختیاری `FlClashCompatibility` (پیش‌فرض `true`) (`Core/Policy.cs`, `App/Monitoring.cs`, `App/Dashboard.cs`, `App/Probes.cs`):** تشخیص امن Overlay/TUN بدون وابستگی اجباری به FlClash، بدون تغییر فایل پیکربندی یا پروفایل‌ها یا System Proxy و بدون Restart پراکسی؛ در عین حفظ مسدودسازی مسیرهای پیش‌فرض غیرمدیریت‌شده (`0.0.0.0/0`).
- **مقصدهای پیش‌فرض HTTPS چندارائه‌دهنده‌ای (`Core/Policy.cs`):** جایگزینی با `www.cloudflare.com`، `www.gstatic.com` و `github.com` با IPv4 معتبر؛ وضعیت DNS همچنان جداگانه گزارش می‌شود و نبود IPv6 عمومی مانع کارکرد IPv4 نیست.

## ۳. نتایج آزمون واقعی End-to-End از طریق موتور NetSwitch (با FlClash فعال و Watchdog مستقل)

| # | سناریو | تشخیص خرابی/بازیابی | تصمیم موتور | اعمال مسیر | اولین HTTPS پراکسی | وضعیت HTTPS | سوکت‌های جدید `FlClashCore` روی رابط فیزیکی |
|---|---|---:|---:|---:|---:|---|---|
| 1 | Baseline (`8`) → **Ethernet (`13`)** | — | — | 50 ms | 4,318 ms | `204` | **40** روی Ethernet `13` (باقی‌مانده روی `8`: 1) |
| 2 | **Ethernet (`13`) → Wi-Fi (`11`)** | — | — | 19 ms | Timeout (22s)* | —* | **105** روی Wi-Fi `11` (باقی‌مانده روی `13`: **0**) |
| 3 | **Wi-Fi (`11`) → USB (`10`)** | — | — | 7 ms | 1,682 ms | `204` | **52** روی USB `10` |
| 4 | **USB (`10`) → Ethernet (`13`)** | — | — | 7 ms | 6,347 ms | `204` | **60** روی Ethernet `13` (باقی‌مانده روی `10`: **0**) |
| 5 | **قطعی واقعی Ethernet → Failover خودکار (`USB 10`)** | 3,956 ms | 1 ms | 5 ms | 1,755 ms | `204` | **31** روی USB `10` (باقی‌مانده روی `13`: **0**) |
| 6 | **بازگشت واقعی Ethernet → Recovery خودکار (`Ethernet 13`)** | 11,909 ms | 0 ms | 12 ms | 3,990 ms | `204` | **35** روی Ethernet `13` (باقی‌مانده روی `10`: **0**) |
| 7 | **Smart Auto و رد اینترنت ضعیف (`Ethernet 13` → `USB 8`)** | — | 0 ms | 8 ms | 2,576 ms | `204` | **52** روی USB `8` |
| 8 | **بازیابی `RouteTransaction.Restore()`** | — | — | 5 ms | — | — | ژورنال حذف شد؛ Watchdog تطابق هر ۴ رابط را تأیید کرد |

*\*توضیح سناریوی ۲ (Wi-Fi `11`):* انتقال واقعی خروجی `FlClashCore` به Wi-Fi `11` در `19 ms` و با `105` سوکت جدید و `0` سوکت باقی‌مانده روی `Ethernet 13` کاملاً تأیید شد؛ ولی در لحظهٔ آزمون، تونل بالادست سرور پراکسی روی خط Wi-Fi `11` پاسخ نداد (در حالی که HTTPS مستقیم روی Wi-Fi `11` با `3/3` پاسخ موفق بود).

- **رفتار اتصال‌های قبلی:** پس از تغییر `InterfaceMetric`، `FlClashCore` اتصال‌های قبلی روی رابط پیشین را ظرف چند ثانیه تخلیه/بسته کرد (در ۵ از ۷ سناریو تعداد سوکت باقی‌مانده روی رابط قبلی به `0` یا `1` رسید) و اتصال‌های جدید روی رابط منتخب برقرار شدند.
- **آزمون‌های رگرسیون خودکار:** `NetSwitch.Tests` با **۳۵ PASS / 0 FAIL** و `NetSwitch.WindowsTests` با **۸ PASS / 0 FAIL / 2 BLOCKED (IPv6 loopback میزبان)**.
- **آزمون فایل اجرایی نهایی (`1.0.0`):** `--diagnose` با خروج `0` (`Proxy/TUN overlay active; managing physical egress priority.`) و `--soak` ۱۰ ثانیه‌ای با خروج `0`، بدون خطا، زمان راه‌اندازی `0.972s`، Working Set برابر `168.0 MiB` و حافظهٔ خصوصی `75.3 MiB`.

## ۴. تحویل نهایی و محدودیت‌های باقی‌مانده

- فایل اجرایی Stable: `C:\Users\Mirax\Desktop\NetSwitch\NetSwitch.exe`
- نسخهٔ Rollback محفوظ: `C:\Users\Mirax\Desktop\NetSwitch\NetSwitch-1.0.0-rc.2.exe`
- ابزار بازیابی اضطراری به‌روزشده: `C:\Users\Mirax\Desktop\NetSwitch\Restore-Network.cmd` و `Restore-Network.ps1`
- بستهٔ نهایی: `C:\Users\Mirax\Desktop\NetSwitch\NetSwitch-1.0.0-Stable-win-x64.zip`
- **محدودیت‌های مستند:** IPv6 عمومی و UDP DNS مستقیم در شبکهٔ فعلی میزبان در دسترس نبودند و مانع کارکرد IPv4 نیستند؛ بهینه‌سازی بیشتر RAM طبق دامنهٔ NETSWITCH-004 انجام نشد؛ کیفیت تونل بالادست پراکسی روی Wi-Fi به شرایط ISP/سرور پراکسی وابسته است.
