BMP - نسخة العرض على جهاز واحد  |  BMP - Single-machine demonstration copy
==========================================================================

العربية
-------
ما هذا؟
  نسخة كاملة من المنصة (الواجهة + واجهة الـ API + المهام الخلفية) تعمل كبرنامج واحد على جهاز واحد،
  ومعها شركة تجريبية جاهزة ("شركة النور للتجارة" تجارة إلكترونيات، و"شكر مطبوعات" مطبعة) فيها منتجات وعملاء وموردون وفواتير ومخزون وتقارير.

المطلوب
  - Windows 10 أو 11 (64 بت). لا حاجة لتثبيت .NET: هو داخل المجلد.
  - SQL Server 2019 أو أحدث على نفس الجهاز أو على جهاز في الشبكة (Express أو Developer أو أي نسخة).
    يحتاج حسابًا يستطيع إنشاء قاعدة بيانات. المنصة تعتمد على SQL Server بالذات.
  - متصفح حديث (Chrome أو Edge أو Firefox).

التشغيل (3 خطوات)
  1) فُكّ ضغط المجلد في مكان تكتب فيه، مثل C:\BMP  (لا تضعه داخل Program Files).
  2) شغّل Start-BMP.cmd. أول مرة ينشئ الملف bmp.settings.json ويتصل بـ SQL Server Express على نفس الجهاز.
     إذا ظهر أنه لا يستطيع الاتصال، افتح bmp.settings.json وعدّل سطر "DefaultConnection" (أمثلة بالأسفل) ثم شغّل مرة أخرى.
  3) يفتح المتصفح تلقائيًا على  http://localhost:5080  . أول تشغيل ينشئ قاعدة البيانات ويجهّز الشركة التجريبية (نحو 20 ثانية).

الحسابات
  كلمات المرور تُولَّد على هذا الجهاز عند أول تشغيل ولا تتكرر بين الأجهزة. تجدها في:  data\ACCOUNTS.txt
  owner@alnoor.demo (المالك) و manager و accountant و sales و cashier و storekeeper كلها @alnoor.demo
  وللمطبعة نفس الأدوار على @shukr.demo (owner@shukr.demo ...)
  admin@bmp.local = مدير المنصة (يعتمد الأنشطة ويدير الباقات).
  جرّب الدخول بأدوار مختلفة لتُظهر للعميل كيف تتغير الشاشات والصلاحيات.

أمثلة سلاسل الاتصال (سطر DefaultConnection في bmp.settings.json)
  SQL Server Express على نفس الجهاز:
    Server=.\SQLEXPRESS;Database=BMP_Demo;Trusted_Connection=True;Encrypt=False;TrustServerCertificate=True
  النسخة الافتراضية (بدون اسم):
    Server=.;Database=BMP_Demo;Trusted_Connection=True;Encrypt=False;TrustServerCertificate=True
  بحساب SQL (مثلًا على جهاز آخر):
    Server=192.168.1.20;Database=BMP_Demo;User Id=bmp;Password=كلمة_السر;Encrypt=False;TrustServerCertificate=True
  (LocalDB:  Server=(localdb)\MSSQLLocalDB;Database=BMP_Demo;Trusted_Connection=True;Encrypt=False;TrustServerCertificate=True
   لم يُجرَّب مع هذه النسخة. الأفضل Express أو Developer.)

مفاتيح أخرى في bmp.settings.json
  "Standalone": { "SeedDemoData": false }    بدون شركة تجريبية (يبقى مدير المنصة فقط)
  "Standalone": { "OpenBrowser": false }     لا تفتح المتصفح
  "Kestrel": { "Endpoints": { "Http": { "Url": "http://0.0.0.0:5080" } } }   السماح لأجهزة الشبكة بالدخول
                                              (افتح المنفذ 5080 في جدار الحماية، والدخول عبر http://اسم-الجهاز:5080)

إيقاف / إعادة تهيئة
  الإيقاف: أغلق نافذة Start-BMP أو اضغط Ctrl+C.
  إعادة الشركة التجريبية من الصفر: أوقف البرنامج، احذف قاعدة البيانات BMP_Demo من SQL Server،
  واحذف المجلد data، ثم شغّل مرة أخرى (تتولد كلمات مرور جديدة).
  النسخ الاحتياطي: انسخ قاعدة البيانات (BACKUP DATABASE) والمجلد data\attachments.

للاستضافة على Plesk (Windows) بدل الجهاز المحلي: اقرأ HOSTING-PLESK.txt.

ملاحظات
  - نسخة عرض: تعمل على HTTP على الجهاز نفسه. للاستخدام الفعلي استخدم الاستضافة العادية (IIS) مع HTTPS
    وسكربتات صلاحيات قاعدة البيانات في مجلد deploy بالمشروع.
  - الدفع الإلكتروني (Thawani) يحتاج اتصالًا بالإنترنت وحسابًا تجريبيًا من المزوّد ورابطًا عامًا للـ webhook،
    فلا يعمل على جهاز محلي بدون ذلك.
  - الشركة التجريبية على الباقة الاحترافية (كل الخدمات بلا حدود) لمدة سنة من أول تشغيل.
  - السجلات: data\logs

English
-------
What is this?
  The complete platform (screens + API + background jobs) as ONE program on ONE machine, with a ready demonstration
  companies ("Al Noor Trading", an electronics trader, and "Shukr Printing", a print shop): products, customers, suppliers, invoices, stock and reports.

You need
  - Windows 10 or 11 (64-bit). No .NET install: it is inside the folder.
  - SQL Server 2019 or later on this machine or on the network (Express, Developer or any edition), with a login that
    may create a database. The platform depends on SQL Server specifically.
  - A modern browser (Chrome, Edge or Firefox).

Start (3 steps)
  1) Unzip somewhere writable, e.g. C:\BMP  (not under Program Files).
  2) Run Start-BMP.cmd. The first time it creates bmp.settings.json and tries SQL Server Express on this PC.
     If it cannot connect, open bmp.settings.json, edit the "DefaultConnection" line (examples above), run it again.
  3) The browser opens at  http://localhost:5080 . The first start creates the database and the demo company (about 20 s).

Accounts
  Passwords are generated on this machine at the first start and differ from machine to machine: data\ACCOUNTS.txt
  owner@alnoor.demo, manager, accountant, sales, cashier, storekeeper (all @alnoor.demo); admin@bmp.local = platform admin.
  Sign in as different roles to show the client how screens and permissions change.

Other keys in bmp.settings.json: see the Arabic section above (same keys).

Stop / reset
  Stop: close the Start-BMP window or press Ctrl+C.
  Reset the demo: stop, drop the BMP_Demo database, delete the data folder, start again (new passwords are generated).
  Backup: BACKUP DATABASE plus the data\attachments folder.

To host it on Plesk (Windows) instead of a local machine: read HOSTING-PLESK.txt.

Notes
  - A demonstration copy: plain HTTP on the same machine. For real use deploy the normal hosts (IIS) with HTTPS and
    the database permission scripts in the repository's deploy folder.
  - Online payments (Thawani) need internet, a test account at the provider and a public webhook address; they do not
    work on a local machine without those.
  - The demo company is on the Professional plan (every service, no limits) for one year from the first start.
  - Logs: data\logs
