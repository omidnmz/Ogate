# Ogate

**[English](#english) · [فارسی](#فارسی)**

A small Windows tool that shows **which apps are talking to the internet**, where they connect, and lets you control it per app: kill switch, allow-list, and **VPN-only** mode (cut the app off when the VPN drops instead of leaking over plain Wi‑Fi).

![Ogate](docs/screenshot.png)

---

## English

### Install
1. Go to **[Releases](https://github.com/omidnmz/Ogate/releases/latest)** and download `Ogate-Setup-x.y.z.exe`.
2. Run it. Windows asks for administrator rights (Ogate writes Windows Firewall rules).
3. SmartScreen may say *"Windows protected your PC"* because the installer isn't code-signed: click **More info → Run anyway**.

Requirements: Windows 10 or 11 (64-bit). .NET Framework 4.8 and Microsoft Edge WebView2 are already part of current Windows; if WebView2 is missing, Ogate shows a download link.

Prefer no installer? Download the `-portable.zip`, extract the **whole folder** and run `Ogate.exe`.

### What it does
- **Built-in guide (Persian)**: opens on first start and from the **؟** button: how to put apps into VPN-only mode, which VPN types work, and what not to do.
- **Corner pill**: green = online, blue = online through a VPN or local proxy, orange = VPN down while some apps are VPN-only, red = offline. Drag it anywhere; click to open the main window.
- **Main window**: apps with live connections, their remote IPs, host names, ports and traffic. Apps that go through a local proxy (xray, v2ray, sing-box…) are labelled *via xray*.
- **Per-app access**, stored as Windows Firewall rules (they work on Wi‑Fi, Ethernet and VPN alike and stay active even when Ogate is closed):
  - **Free**: no limit.
  - **VPN only**: the app is blocked on every non-VPN adapter. If the VPN or proxy dies, the app loses the internet; it does not fall back to Wi‑Fi.
  - **Allow-list**: only listed IPs, networks (`1.2.3.0/24`), ranges or domains.
  - **Block**: full kill switch.
- **Emergency reset**: menu → *Remove all Ogate rules*. Uninstalling also removes every rule.

### Limitations
- Windows does not report the remote address of UDP sockets (QUIC, calls, games). Blocking still covers UDP.
- Windows Firewall does not filter loopback (`127.0.0.1`). For an app that uses a local proxy, *Block* only stops its direct traffic; *VPN only* works as expected.
- Rules are per executable. Services inside `svchost.exe` can't be controlled individually.

### Build from source
```
dotnet build src/Ogate.csproj -c Release
iscc installer/Ogate.iss        # optional, needs Inno Setup 6
```
Pushing a tag like `v0.4.0` builds the installer and the portable zip on GitHub Actions and publishes a release.

---

<div dir="rtl">

## فارسی

### نصب
۱. به صفحهٔ **[Releases](https://github.com/omidnmz/Ogate/releases/latest)** بروید و فایل `Ogate-Setup-x.y.z.exe` را دانلود کنید.
۲. اجرایش کنید. ویندوز اجازهٔ Administrator می‌خواهد، چون Ogate قوانین فایروال ویندوز را تغییر می‌دهد.
۳. اگر SmartScreen پیغام «Windows protected your PC» داد، روی **More info** و بعد **Run anyway** بزنید. این پیغام به این دلیل است که فایل نصب امضای دیجیتال ندارد.

پیش‌نیاز: ویندوز ۱۰ یا ۱۱ (۶۴ بیتی). ‎.NET Framework 4.8‎ و Edge WebView2 در ویندوزهای امروزی از قبل نصب‌اند.

نسخهٔ بدون نصب: فایل `-portable.zip` را دانلود کنید، **کل پوشه** را اکسترکت کنید و `Ogate.exe` را اجرا کنید.

### چه کار می‌کند
- **آموزش داخل برنامه**: بار اول خودکار باز می‌شود و همیشه با دکمهٔ **؟** بالای پنجره در دسترس است: چطور برنامه‌ها را به حالت «فقط با VPN» ببرید، با چه VPNهایی کار می‌کند و چه کارهایی نکنید.
- **نوار کوچک گوشهٔ صفحه**: سبز یعنی آنلاین، آبی یعنی آنلاین از طریق VPN یا پروکسی، نارنجی یعنی VPN قطع است و برنامه‌های «فقط با VPN» قطع شده‌اند، قرمز یعنی آفلاین.
- **پنجرهٔ اصلی**: برنامه‌های متصل، IP مقصد، نام میزبان، پورت و حجم دیتا. برنامه‌هایی که از پروکسی محلی (xray، v2ray، sing-box و …) رد می‌شوند با برچسب «از طریق xray» نشان داده می‌شوند.
- **کنترل هر برنامه** با قوانین فایروال ویندوز. این قوانین روی Wi‑Fi، کابل و VPN یکسان کار می‌کنند و حتی وقتی Ogate بسته است فعال می‌مانند:
  - **آزاد**: بدون محدودیت.
  - **فقط با VPN**: اگر VPN یا پروکسی قطع شود، برنامه هم قطع می‌شود و سراغ Wi‑Fi مستقیم نمی‌رود.
  - **فقط آدرس‌های مجاز**: فقط IP، شبکه، بازه یا دامنه‌هایی که می‌نویسید.
  - **قطع کامل**: کیل‌سویچ.
- **بازگشت اضطراری**: منو ← «حذف همهٔ قوانین». با Uninstall کردن برنامه هم همهٔ قوانین پاک می‌شوند.

### محدودیت‌ها
- ویندوز برای UDP (مثل QUIC، تماس و بازی) آدرس مقصد را گزارش نمی‌کند. مسدودسازی روی UDP اعمال می‌شود.
- فایروال ویندوز ترافیک داخلی `127.0.0.1` را کنترل نمی‌کند. برای برنامه‌ای که از پروکسی محلی رد می‌شود، «قطع کامل» فقط اتصال مستقیمش را می‌بندد. «فقط با VPN» درست کار می‌کند.

</div>

## License
MIT
