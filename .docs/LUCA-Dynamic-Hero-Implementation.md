# LUCA — Dynamic Hero / دستور کار اجرایی Multi-Agent

**هدف:** توسعه Hero موجود صفحه اصلی LUCA به یک سیستم انتخاب مدل نمایش از صفحه ویرایش Hero در پنل مدیریت، با حفظ داده‌ها، Theme، SEO، ISR و معماری پروژه. این سند مشخصات پیاده‌سازی است، نه گزارش کد اجراشده.

**Repository:** https://github.com/hamidrezafallahi/luca-dev — branch `master` (بررسی سورس عمومی در 2026-12-02).

## 1. دستور شروع برای Orchestrator

- ریشه را با `git rev-parse --show-toplevel` و Codex home را با `CODEX_HOME` یا `~/.codex` تشخیص بده. global `AGENTS.md`، همه فایل‌های `agents/*.toml` و استانداردهای global `.docs` را بخوان. سپس `AGENTS.md` پروژه و دستورهای nested و `.docs/agent-orchestration.md`، `.docs/feature-implementation.md`، `.docs/frontend-design-system.md` و `.docs/landing-page-cms.md` را بخوان. نام agent واقعی را از registry استخراج کن؛ نام‌های زیر نقش هستند، نه ادعای وجود agent خاص.
- یک startup report کوتاه شامل agentها، مدل/effort در صورت دسترسی، مسئولیت، فایل‌های مالکیت و dependency ارائه کن. از planner/architect، theme explorer، UI/UX designer، backend implementer، database reviewer، frontend implementer و visual QA به تعداد لازم استفاده کن. تحلیل مستقل backend و طراحی می‌توانند موازی باشند؛ تغییر قرارداد، migration و integration به ترتیب انجام شوند.
- ابتدا وضعیت git، تغییرات کاربر، وابستگی‌ها، قرارداد API و مسیر واقعی editor را بررسی کن. هیچ فایل نامرتبط را تغییر نده. commit، push، merge، deploy و اجرای migration روی دیتابیس production بدون مجوز ممنوع است.
- سند را به عنوان requirement اجرا کن، نه کد آماده copy/paste. نام‌های پیشنهادی DTO/route/فایل جدید را با naming واقعی پروژه تطبیق بده؛ تفاوت‌های موثر را گزارش کن. اگر قرارداد فعلی تغییری کرده است، ابتدا طرح را با سورس checkout هماهنگ کن.

## 2. وضع موجود؛ مبنای تصمیم

| مسیر تاییدشده | مشاهده و اثر بر طراحی |
|---|---|
| `BackEnd/Domain/Entities/Slider.cs` | کلاس واقعی `Slide : BaseEntity` است، نه `Slider`. جدول `Slides` برای Hero است. |
| `FrontEnd/lib/landing.ts` | نوع `LandingSlide`، `getSlides()` و `pickHeroSlide()`؛ داده از `Landing/slide?OnlyActives=true` با tags `Landing/slide` و `landing` و revalidate=60 می‌آید. |
| `FrontEnd/app/[locale]/page.tsx` | `getSlides` و `getHomeSlides` و composition را می‌خواند. Hero اجباری و نخستین section است و `LandingHero slide={hero}` را رندر می‌کند. |
| `FrontEnd/components/organisms/landingHero.tsx` | Server Component؛ متن، لینک locale-aware، H1 و fallback تصویر `/images/landingPage/11.jpg`؛ ارتفاع فعلی 520px و در xl برابر 640px. |
| `FrontEnd/components/organisms/heroMedia.tsx` | Client Component مشترک؛ art direction موبایل با breakpoint 768، picture/getImageProps، poster، ویدیو، reduced motion، save-data، play/pause. کامنت نشان می‌دهد در sign-in نیز استفاده می‌شود؛ تمام call siteها را پیدا کن. |
| `FrontEnd/app/[locale]/layout.tsx` + `FrontEnd/lib/theme.ts` | Theme فعال و فونت از بک‌اند، CSS متغیرهای runtime و `dir`/locale؛ بدون dynamic cookies برای storefront. |
| `FrontEnd/tailwind.config.ts` + `FrontEnd/style/globals.css` | semantic tokens، typography LUCA، گوشه‌های مربع و بدون سایه در طراحی معمول. |
| `FrontEnd/package.json` | Next 15.5.28، React 19، Tailwind 3.4، next-intl، Redux Toolkit، react-hook-form، Yarn 1؛ در manifest بررسی‌شده Swiper/Motion/GSAP وجود ندارد. |

**مرز بررسی:** مسیر دقیق controller/handler/DTO/EF configuration، admin editor، EntityConfig و BFF invalidation از وب به طور کامل قابل تایید نبودند. پیاده‌کننده باید پیش از تغییر، آن‌ها را در checkout پیدا و trace کند؛ این سند نام‌های احتمالی آن فایل‌ها را واقعیت قطعی فرض نمی‌کند. وضعیت واقعی DB و deployment بررسی نشده و هیچ build/test اجرا نشده است.

```sh
rg -n 'class Slide\b|DbSet<Slide>|SetHero\(|ClearMobileBanner|ClearVideo|Landing/slide|pickHeroSlide|LandingHero|HeroMedia|SecondUrlTextFa|TitleOpacity' BackEnd FrontEnd
rg -n 'EntityConfigConfiguration|revalidateTag|revalidatePath|refreshStorefront|homeSlides|Landing/slide' BackEnd FrontEnd
```

### 2.1 قرارداد موجود Slide که نباید شکسته شود

`BannerUrl`, `BannerTitle`, `BannerDescription`, `FirstUrl`, `SecondUrl`, `SecondUrlTextFa`, `SecondUrlTextEn`, `VideoUrl`, `MobileBannerUrl`, `MobileVideoUrl`, `IsHero`, `TitleOpacity` و فیلدهای BaseEntity.

- `FirstUrl` الزامی و مقصد کلیک روی رسانه است. لینک دوم اختیاری است؛ اگر داده شود هر دو متن فارسی/انگلیسی الزامی و حداکثر 100 کاراکترند. عنوان و توضیح اختیاری‌اند؛ `TitleOpacity` در بازه 0..100 و تنها بر عنوان/توضیح اثر دارد، نه CTA. null در update فعلی برای بسیاری از فیلدها به معنی عدم تغییر است؛ حذف رسانه با عملیات clear موجود انجام می‌شود.
- `pickHeroSlide` ابتدا `isHero` سپس اولین مورد دارای `videoUrl` و سپس اولین slide را برمی‌گزیند. قرارداد فعلی اولویت و fallback را حفظ کن؛ بی‌دلیل semantics `IsHero` را تغییر نده. بررسی کن activation فعلی چگونه یکتایی را تضمین می‌کند؛ اگر ضعف همزمانی وجود دارد، با راهکار مطابق repo رفع یا گزارش کن.
- **`HomeSlide` / `HomeSlides` / `LandingSlider` مستقل هستند.** جدول، API، ترتیب، مدیریت و رندر آن بخش را برای Hero استفاده نکن.
- عنوان/توضیح فعلی مشترک میان localeها هستند، اما متن لینک دوم ترجمه جدا دارد. این feature نباید بدون تصمیم جداگانه migration ترجمه عنوان/توضیح انجام دهد. UI labelهای جدید و متن‌های کنترلی باید `fa/en` باشند.

## 3. مدل‌های نمایش — scope نسخه اول

انتخاب نوع یک preset مستقل است؛ کارفرما هم‌زمان تنها یک مدل را برای Hero فعال می‌بیند. مدل‌های ترکیبی دلخواه یا کد CSS/JS قابل تزریق در admin در این نسخه وجود ندارند. همه مدل‌ها از همان Slide و Theme استفاده می‌کنند.

| کلید ذخیره‌شده | عنوان پنل | تعداد رسانه/بنر | ابزار پایه |
|---|---|---|---|
| `legacy` | کلاسیک (نمای فعلی) | 1 | HeroMedia موجود |
| `fullscreen` | تمام‌صفحه | 1 | CSS / Tailwind + picture |
| `video` | پس‌زمینه ویدیویی | 1 | HeroMedia + native video |
| `parallax` | حرکت لایه‌ای | 1 | CSS transform + محدودۀ client کوچک |
| `marquee` | نوار تصویری متحرک | 2–8 | CSS keyframes + fallback scroll-snap |
| `carousel` | اسلایدر بنر | 2–8 | CSS scroll-snap + کنترل React یا Embla با توجیه |
| `split` | تصویر و متن دو بخشی | 1 | CSS Grid + picture |

مدل‌های اولویت‌دار کارفرما fullscreen/video/parallax/marquee هستند. carousel و split برای پوشش کمپین‌ها و معرفی دقیق محصول اضافه می‌شوند. legacy برای سازگاری با داده‌های موجود ضروری است. 3D/WebGL، Bento Grid و scroll-pinning پیچیده فعلاً خارج scope هستند.

### 3.1 LegacyHero — حفظ دقیق رفتار موجود

- `LandingHero` فعلی را به renderer قابل reuse تبدیل کن یا در wrapper به عنوان مسیر legacy نگه دار؛ همان اندازه، تصویر/ویدیو، scrim، متن، CTA، mobile art direction و fallback. تغییر type به legacy باید بدون از دست دادن فایل‌ها ممکن باشد.
- در migration همه رکوردهای پیشین به `legacy` برسند (حتی اگر VideoUrl داشته باشند). بدین ترتیب سایت پس از انتشار feature ظاهر سابق را حفظ می‌کند. property missing/null/unknown در خواندن نیز legacy است.
- شرط «legacy از ویدیو استفاده می‌کند» عامدانه است؛ fullscreen برخلاف آن به صورت image-only رندر می‌شود. رفتار shared `HeroMedia` برای دیگر صفحات تغییر نکند.

### 3.2 FullscreenHero — نمای تمام‌صفحه تصویری

- هدف: عکس editorial از محصول/لوپ دندان‌پزشکی و معرفی برند با حس مینیمال. تصویر تمام عرض، `object-cover`، بدون کارت، بدون rounded/shadow، focal point مرکزی پیش‌فرض.
- ارتفاع هدف: 100% ارتفاع viewport قابل مشاهده پس از در نظر گرفتن هدر واقعی و announcement (اگر در layout فضا اشغال می‌کنند). از `svh` با fallback `vh` و ارتفاع حداقلی مناسب استفاده کن؛ موبایل با تغییر نوار مرورگر پرش نکند. از اندازه ثابت فرضی header یا `window.innerHeight` در SSR اجتناب کن؛ اگر offset پویا لازم است، با shared header contract/ResizeObserver محدود هماهنگ کن. با بزرگ‌ترین فونت یا متن بلند اجازه افزایش ارتفاع بده، CTA بریده نشود.
- عنوان/توضیح و لینک دوم در مرکز پایین، مطابق current Hero؛ امکان انتخاب start/center/end در صورت استفاده از common alignment (در v1 فقط مرکز ثابت). کنتراست عکس با scrim کنترل شود. `FirstUrl` لینک سطح رسانه؛ overlay فقط همان سطح را بپوشاند.
- image-only، ویدیوهای ذخیره‌شده را نگه دار ولی درخواست دانلود نده. تصویر موبایل اختیاری و fallback desktop. ابعاد media پیشنهادی 1920×1080 و 1080×1440 یا 1080×1920 متناسب با crop؛ الزامی به یک نسبت واحد نیست.
- SSR کامل؛ بدون dependency جدید یا انیمیشن اجباری. معیار: محتوای اولین viewport آماده، بدون اسکرول افقی، بدون overlap header/CTA.

### 3.3 VideoBackgroundHero — ویدیوی سینمایی

- از `HeroMedia` استفاده کن؛ ویدیو MP4/WebM تاییدشده از backend، muted/loop/playsInline، poster اجباری، ویدیوی دسکتاپ یا موبایل باید موجود باشد. نسخه‌های viewport طبق رفتار کنونی به یکدیگر fallback شوند.
- poster اولیه HTML و LCP باشد؛ ویدیو فقط بعد از hydration و انتخاب قطعی breakpoint (حالت اولیه viewport نامشخص) attach شود تا فایل desktop لحظه‌ای روی موبایل درخواست نشود. روی تغییر source، ready/play state reset شود؛ خطای playback/autoplay به poster برگردد و promise rejection کنترل شود.
- reduced motion، save-data و شبکه کند → poster بدون دریافت فایل ویدیو؛ تغییر preference به شکل قابل پیش‌بینی واکنش بگیرد. video فقط در viewport/صفحه visible پخش شود؛ pause دستی نباید با observer ناخواسته override شود. play/pause قابل focus و localized و خارج از link overlay؛ اگر autoplay شکست خورد و policy اجازه می‌دهد کنترل Play قابل استفاده باشد.
- اندازه پیش‌فرض full-bleed viewport همانند fullscreen؛ متن قابل خواندن با scrim. ویدیو تزئینی و aria-hidden؛ اگر محتوای معنایی مهم دارد باید اطلاعات متنی معادل فراهم باشد. صدا auto-play نشود.
- پیشنهاد رسانه: 6–12 ثانیه loop بدون برش محسوس، H.264 MP4 یا WebM، حجم هدف desktop حدود 5–8MB و mobile 2–4MB در صورت کیفیت کافی. این اهداف UX هستند؛ محدودیت حقیقی upload و MIME را از repo استخراج کن. backend پسوند، MIME/content و حجم و مسیر را validate کند، حد موجود را شل نکند. Cache و Range request برای ویدیو verify شود.
- در failure یا فقدان ویدیو روی داده قدیمی، fallback fullscreen poster. انتخاب یا فعال‌سازی جدید video بدون media معتبر رد شود.

### 3.4 ParallaxHero — حرکت آرام لایه‌ها

- تصویر پس‌زمینه با scroll کمی کندتر از جریان صفحه حرکت کند؛ متن و CTA لایه مستقل و ثابت نسبت به section، بدون pin کردن صفحه و بدون scroll hijack. تصویر نسبت به container overscan داشته باشد تا حین transform فضای خالی دیده نشود.
- target حرکت کل حدود 48–100px دسکتاپ، حداکثر پیشنهادی 12% ارتفاع قاب؛ محدود، آرام و نه zoom نمایشی سنگین. mobile <768 و reduced-motion: static fullscreen. از `background-attachment: fixed` برای موبایل اجتناب کن.
- ابتدا CSS scroll-driven با feature detection و fallback استاتیک؛ اگر support matrix کافی نیست از client island سبک با passive scroll، requestAnimationFrame، IntersectionObserver و transform استفاده کن. فقط در محدوده دید فعال؛ cleanup listeners/observer/frame در unmount. state React در هر frame تغییر نکند. هیچ package برای افکت ساده نصب نشود.
- image-only، poster اولیه سرور، no CLS؛ overlay link و متن داخل لایه‌ای که transform نمی‌گیرد. حرکت خارج از section روی header/بخش بعد تاثیر نگذارد.
- اگر viewport کوتاه یا فونت بزرگ باشد به layout استاتیک امن degrade شود.

### 3.5 MarqueeHero — گالری تصویری پیوسته

- هدف: نمایش چند نمای محصول یا فضای کلینیک/کمپین در بالا، نه marquee متن تبلیغاتی. عنوان/توضیح و لینک دوم فقط از Slide اصلی و خارج از track متحرک هستند؛ متن خوانا، ثابت و theme-aware.
- رسانه‌ها: تصویر Slide اصلی + بنرهای همراه مرتب‌شده؛ 2 تا 8 تصویر. تصویر کارت‌ها با `object-cover`، بدون سایه/گوشه گرد، gap پیشنهادی 12–16px و نسبت تقریباً 4:5 یا 3:4. دسکتاپ 3–4 کارت قابل مشاهده، تبلت 2–3 و موبایل 1–1.5 کارت بسته به عرض. در image-only mode ویدیوها درخواست نشوند.
- هر کارت از `FirstUrl` همان Slide لینک می‌گیرد، نام دسترسی از عنوان یا ترجمه عمومی مناسب. از link nested اجتناب کن. CTA دوم از اصلی جدا است.
- CSS keyframes `translateX` با سرعت خطی آرام (هدف حدود 25–40px/s)، دو گروه تصویری هم‌اندازه برای loop بدون jump، فاصله انتها و ابتدا یکسان. گروه اصلی در DOM تنها مجموعه قابل دسترسی و focus است؛ cloneها `aria-hidden` و inert/بدون لینک قابل focus باشند. اگر clone قابل مشاهده است به شکل pointer-safe رفتار کند (کنترل pause و navigation دستی یا تغییر به track اصلی هنگام interaction)؛ برای cloneها لینک جعلی یا inaccessible نساز. برای کم بودن عرض track، loop ایمن یا static scroll-snap به جای فضای خالی.
- کنترل Play/Pause همیشه برای حرکت طولانی وجود داشته باشد؛ hover و keyboard focus حرکت را موقتاً متوقف کند و pause دستی اولویت داشته باشد. هنگام focus/interaction، track به نسخه دستی و scrollable قابل navigation تبدیل شود بدون پریدن focus؛ reduced motion پیش‌فرض static horizontal scroll-snap. UI کنترل‌ها و ترتیب خواندن RTL/LTR صحیح؛ direction حرکت در CSS به طور صریح و تست‌شده تعریف شود.
- تصویر اول priority، سایر تصاویر مطابق اندازه واقعی `sizes` و lazy/low priority؛ clones درخواست اضافه‌ی ناخواسته تولید نکنند. اگر تعداد معتبر کمتر از 2 شد → fullscreen بنر اصلی. فعال‌سازی جدید بدون تعداد کافی reject شود.

### 3.6 CarouselHero — اسلایدر اصلی کمپین

- full-bleed image carousel (نه HomeSlider). Slide اصلی frame اول است و بنرهای همراه به ترتیب مدیریت‌شده بعد از آن؛ عنوان و توضیح و لینک‌ها از همان frame؛ ویدیوها در v1 نادیده گرفته شوند تا چند stream موازی نداشته باشیم.
- افکت پیش‌فرض slide نرم (حدود 350–500ms)؛ امکان fade فقط اگر به accessibility/SSR آسیب نزند و به عنوان option تایید شده باشد. swipe موبایل، دکمه قبل/بعد، indicator یا شمارنده. autoplay پیش‌فرض خاموش؛ در صورت پشتیبانی بعدی باید pause و reduced motion و focus/hover و visibility policy داشته باشد. loop اجباری نیست، در v1 wrap کنترل‌شده یا انتهای محدود با رفتار مستند.
- H1 فقط یک بار (عنوان Slide اصلی یا ترجمه fallback) و مستقل از تغییر اسلاید. متن اسلاید بعدی heading سطح مناسب یا paragraph است؛ H1 تکرار یا aria-live پر سروصدا تولید نشود. اگر عنوان اصلی در اسلاید اول نمایش داده شود، از H1 تکراری مخفی پرهیز کن؛ می‌توان یک H1 ثابت sr-only و متن بصری اسلایدها را non-H1 قرار داد.
- لینک رسانه و لینک دوم در frame فعال، nav بالاتر از overlay؛ frameهای غیرفعال در tab order نباشند. Swipe نباید کلیک تصادفی لینک را فعال کند، اسکرول عمودی موبایل نباید قفل شود. RTL keyboard/arrows و drag درست؛ index همواره logical. first frame سرور، سایر frameها lazy/low؛ focus بعد از nav حفظ شود.
- راهکار: CSS scroll-snap + کوچک‌ترین controller client قابل QA. اگر loop/touch/RTL با این روش شکننده شد، Embla را بعد از بررسی نسخه سازگار با React 19 و lockfile نصب کن؛ Swiper تنها اگر قابلیت ضروری ثابت شد. نصب همزمان چند carousel library ممنوع. هیچ SSR:false برای کل Hero.
- کمتر از 2 بنر معتبر → fullscreen؛ انتخاب جدید با تعداد ناکافی reject.

### 3.7 SplitScreenHero — نمایش دو ستونه

- مناسب معرفی فنی لوپ، ویژگی محصول، لینک تماس یا خرید. desktop: grid حدود 45% متن و 55% تصویر؛ سمت متن `inline-start` (فارسی راست، انگلیسی چپ)، تصویر `inline-end`. mobile: تصویر اول سپس متن؛ از layout مناسب focus order استفاده کن و ترتیب معنایی را حفظ کن.
- سطح متن `bg-store-surface` یا `bg-store-muted`، title `luca-h1`، body `text-store-subtle`، CTA `luca-link`/store-btn با tokens. تصویر بدون سایه/کادر تزئینی. `object-cover` و responsive sizes نزدیک 55vw در desktop و 100vw mobile. ویدیو درخواست نشود.
- `FirstUrl` فقط روی تصویر؛ لینک دوم در پنل متنی. متن و CTA به اندازه نیاز رشد کنند؛ اگر عنوان و توضیح هر دو خالی هستند و لینک دوم هم نیست، از fullscreen استفاده کن یا در زمان Save پیام اعتبارسنجی بده؛ انتخاب جدید split بدون متن/CTA کافی مجاز نباشد. H1 fallback همچنان وجود دارد. opacity فقط title/description و نه CTA.

## 4. قرارداد داده — تغییر حداقلی و سازگار

### 4.1 نوع نمایش روی Slide

پیشنهاد تصمیم v1: نوع نمایش روی **رکورد اصلی Slide** ذخیره شود، نه global ThemeSetting و نه نوع HomeSlide. هر بنر preset خود را نگه می‌دارد؛ انتخاب `IsHero` تعیین می‌کند کدام preset زنده است. تغییر Theme رنگ/فونت است، تغییر Hero ساختار نمایش است؛ دو موضوع را ادغام نکن.

- نام پیشنهادی domain: `HeroDisplayType` (enum با اعداد پایدار `Legacy=0, Fullscreen=1, Video=2, Parallax=3, Marquee=4, Carousel=5, Split=6`). EF ترجیحاً integer با default 0؛ اگر repo enum را string نگه می‌دارد با قرارداد همان repo هماهنگ کن. مقدار API به شکل string lowercase ثابت؛ نگاشت explicit backend و frontend؛ عدد ناشناخته در mutation رد شود. اگر سیستم موجود serialization دیگری دارد، adapter سازگار و تست contract لازم است.
- `public HeroDisplayType HeroDisplayType { get; private set; } = HeroDisplayType.Legacy;` صرفاً نمونه مفهومی است؛ نام نوع و property را برای resolution درست C# طبق پروژه تنظیم کن. Domain method مانند `SetHeroDisplayType` با اعتبارسنجی `Enum.IsDefined` و audit مطابق `BaseEntity`؛ create/update قدیمی بدون فیلد جدید رفتار قبلی داشته باشد.
- v1 به config JSON آزاد، HTML یا اسم React component ذخیره‌شده در DB نیاز ندارد. ارتفاع، سرعت و layout presets ثابت و مستند هستند. Theme از ThemeSetting می‌آید. اگر بعدها تنظیمات ضروری اضافه شد به صورت محدود و typed توسعه بده.

### 4.2 بنرهای همراه برای Marquee و Carousel

`pickHeroSlide` امروز تنها یک رکورد می‌دهد. استفاده خودکار از همه active slides ممنوع: ممکن است بنرهای آرشیو/کمپین نامرتبط وارد صفحه شوند. برای این دو preset، انتخاب و ترتیب companion صریح نیاز است.

- پیشنهاد: جدول رابطه `HeroSlideItems` با `HeroSlideId` (رکورد اصلی)، `ItemSlideId` (ارجاع به Slide موجود)، `DisplayOrder` (1..7؛ primary در index 0 ضمنی). نام واقعی mapping مطابق conventions. unique `(HeroSlideId, ItemSlideId)` و `(HeroSlideId, DisplayOrder)`، FK مناسب و strategy حذف طبق soft delete repo؛ بدون self reference و duplicate. هیچ تکرار media path در این جدول و هیچ کپی HomeSlide.
- یک مجموعه رابطه برای دو preset چندآیتمی مشترک باشد؛ تغییر به مدل single روابط را پاک نکند. بازگشت به carousel/marquee همان companionها و ترتیب را بازیابی کند؛ حذف صریح لیست از admin مجاز است اما در حالت multi باید حداقل 1 companion معتبر بماند.
- فقط بنرهای فعال، غیرحذف‌شده، دارای BannerUrl معتبر در رندر عمومی. companion لازم نیست `IsHero` باشد؛ حتی اگر در گذشته Hero اصلی بوده مشکلی نیست. فقط یک سطح رابطه خوانده شود؛ هرگز recursive renderer از نوع companion فراخوانی نشود. انتخاب primary به روش فعلی باقی بماند.
- برای create/update/activation نوع multi، وجود 1..7 companion معتبر با دسترسی مدیریتی بررسی شود؛ validate نهایی بعد از اعمال تغییرات media، پیش از commit. اگر بعداً companion deactivate/delete شد، public فقط آیتم‌های معتبر را نمایش دهد و در صورت کمتر از 2 آیتم fallback fullscreen؛ admin هشدار واضح داشته باشد. hard delete مطابق FK policy، هیچ dangling public reference.
- write type و ordered IDs در یک تراکنش؛ replacement ترتیب به صورت امن در برابر unique index (حذف و درج با flush کنترل‌شده در transaction یا روش موجود). save قدیمی بدون فیلدها روابط را تغییر ندهد. اگر رقابت همزمان و lost update در پروژه راهکار دارد همان را رعایت کن.

### 4.3 نمونه DTO / JSON contract پیشنهادی

این payload نمونه مفهومی است، endpoint و casing واقعی DTO/form fields باید از سورس trace شوند. پاسخ GET قبلی را نشکن، فقط فیلدهای additive اضافه کن. در public projection بهتر است companion IDs در همان لیست slides موجود باشند تا fetch اضافه ایجاد نشود؛ batch load relation به جای N+1؛ admin می‌تواند وضعیت companion غیرفعال را هم ببیند.

```json
{
  "id": 42,
  "isHero": true,
  "bannerUrl": "/uploads/hero/main.webp",
  "mobileBannerUrl": "/uploads/hero/main-mobile.webp",
  "firstUrl": "/products",
  "bannerTitle": "LUCA",
  "titleOpacity": 100,
  "heroDisplayType": "carousel",
  "heroItemSlideIds": [57, 63, 81]
}
```

- Update بدون `heroDisplayType` یا `heroItemSlideIds` = preserve. `heroItemSlideIds: []` = clear صریح؛ null/omission = بدون تغییر (document و test). برای JSON patch یا multipart mapping مطابق route فعلی؛ اگر multipart است آرایه با convention موجود (repeated/indexed fields) encode شود؛ clear explicit flag فقط اگر binder خالی را تشخیص نمی‌دهد. هرگز به طور ضمنی حذف فایل یا relation نکن.
- DTOهای list/detail/public، create/update command و validation، domain mutation، repository/projection، EF configuration و migration، controller/BFF و frontend model/form همگی به‌روزرسانی شوند. route موجود را توسعه بده؛ اگر عملیات media جدا است و نمی‌توان atomic نمود، ترتیب upload/metadata و failure recovery را طبق قرارداد پروژه طراحی و گزارش کن. هیچ ادعای transaction مشترک DB/filesystem نکن.
- migration additive: ستون non-null/default legacy، table/index/FK و model snapshot؛ داده موجود دست‌نخورده. upgrade روی DB تست با رکوردهای فعلی و downgrade/rollback عملیاتی بررسی شود؛ downgrade اطلاعات مدل جدید را از دست می‌دهد، مستند شود. هیچ migration live بدون مجوز.

## 5. معماری FrontEnd / Server Rendering

### 5.1 ساختار پیشنهادی فایل‌ها (نام‌های جدید نمونه‌اند)

```text
FrontEnd/
  app/[locale]/page.tsx                 # فقط wiring Hero، ترتیب بخش‌ها حفظ
  lib/landing.ts                       # API + LandingSlide extension، server-only
  lib/heroContract.ts                  # pure serializable types/normalization (پیشنهادی)
  components/organisms/landingHero.tsx  # server adapter و انتخاب preset
  components/organisms/heroMedia.tsx    # حفظ default behavior؛ options افزایشی
  components/organisms/hero/
    HeroRenderer.tsx                  # static allowlist / switch؛ قابل استفاده در preview
    LegacyHero.tsx
    FullscreenHero.tsx
    VideoBackgroundHero.tsx
    ParallaxHero.tsx
    MarqueeHero.tsx
    CarouselHero.tsx
    SplitScreenHero.tsx
    HeroCopy.tsx                      # title/description/CTA semantics
    HeroImage.tsx                     # art direction، sizes، priority
    HeroControls.tsx                  # shared accessible controls در صورت نیاز
    hero.module.css                   # scoped motion/keyframes در صورت نیاز
```

- `landingHero.tsx` موجود server adapter بماند: locale و translations، `toMediaUrl` و لینک safe، انتخاب primary و ordered companions را resolve کند. `page.tsx` یا همان adapter با ورودی `slides` و `slide`، از همان `getSlides()` استفاده کند. `pickHeroSlide` را بدون دلیل تغییر نده. mapping pure از DTO به view model و fallback را تست کن.
- `HeroRenderer` pure و server-compatible، `switch` exhaustiveness/allowlist روی normalized key؛ بدون `import(dbValue)`، eval، injection یا انتخاب class خام از DB. فقط Carousel/Marquee/Parallax/video control islands client باشند. هیچ whole-page `use client`، `ssr:false`، یا fetch پس از hydration برای محتوای اصلی.
- از `import type` برای typeهای `server-only` یا انتقال pure contract به فایل مستقل استفاده کن تا admin/client به `lib/landing.ts` وابسته runtime نشود. UI preview همان view model و layout renderer را consume کند. اگر استفاده از یک renderer در client preview به boundary server-only منجر می‌شود، pure presentational layouts مشترک و adapterهای جدا برای storefront/admin بساز؛ تمام rendererها را در client bundle storefront بار نکن.
- `HeroMedia` موجود به صورت backwards compatible props اختیاری برای `imageOnly`, `priority`, `sizes`, `objectPosition` (فقط در صورت نیاز) بگیرد؛ preload برای همه آیتم‌ها صادر نشود. قابلیت مشترک `picture` و responsive source را به `HeroImage` استخراج کن اگر reuse در سایر presetها لازم است، بدون تغییر sign-in.
- لینک: `toHref` فعلی را trace و harden کن؛ internal route با locale prefix فقط یک بار، `https/http` طبق policy، query/hash حفظ، reject `javascript:`, `data:`, protocol-relative یا URL malformed. external link مطابق الگوی پروژه؛ از `target=_blank` بی‌دلیل استفاده نشود. لینک overlay فقط media، nav/play/CTA بالاتر از overlay و focus visible. پیش‌نمایش admin navigation خارجی/داخلی انجام ندهد.
- یک H1 معتبر در تمام حالت‌ها حتی بدون Slide؛ `TitleOpacity=0` متن معنایی را از HTML حذف نکند، می‌تواند sr-only شود. متن معمول از ترجمه موجود fallback در صورت نبود عنوان. از hidden focusable یا duplicate accessible label بپرهیز. سایر sections و JSON-LD unchanged.

### 5.2 ISR / cache

- همان server-only `getSlides()` با `next: { revalidate: 60, tags: ['Landing/slide','landing'] }` و `page.tsx` `revalidate=60` حفظ شود. اگر projection جدید نیاز به data endpoint جدا داشت، tags/invalidation هر دو را هماهنگ کن؛ ترجیح به همان GET موجود.
- مسیر mutation موجود admin→BFF→API را trace کن. پس از موفقیت واقعی metadata/media/activation/delete/companion order، invalidation موجود landing و `Landing/slide` و home pathهای `/fa` و `/en` (طبق convention نسخه Next) اجرا شود. `themeSettings` برای تغییر Theme جدا بماند. refresh داخل admin تنها به معنی storefront invalidation نیست.
- تغییر نوع پس از یک بار deploy این feature بدون build و restart ممکن است؛ cache immediate از invalidation موفق و fallback معمول 60 ثانیه با درخواست بعدی. در stale/failure ادعای انتشار آنی نکن؛ UI خطای invalidation و امکان retry در صورت نیاز. آزمون production `next build && next start` یا محیط مشابه برای ISR لازم است.

## 6. Theme و استاندارد طراحی LUCA — الزامی

مسیر موجود: `ThemeSettings/active` → `lib/theme.ts` (`getActiveTheme`, `themeToCss`) → layout locale و `<style id="site-theme">` → CSS variables و Tailwind semantic utilities. Theme فعال روی fallback palette اولویت دارد. هیچ ThemeProvider جدید، palette جدا یا override global نساز.

| کاربرد | کلاس/توکن موجود |
|---|---|
| سطح storefront | `bg-store-surface`, `bg-store-muted`, `--store-surface-solid` |
| متن / توضیح | `text-store-text`, `text-store-subtle` |
| border | `border-store-border`, `--store-border` |
| accent/focus/CTA | `bg-primary`, `text-primary`, `--primary-color`, `luca-link`, `store-btn` |
| تیتر | `luca-h1`, `font-display`, `--font-display`, `--heading-scale`, `--heading-weight-shift` |
| متن معمول | `font-body`, `--font-body`, `--text-scale`, `--weight-shift` |
| admin | `--admin-surface`, `--admin-surface-elevated`, `--admin-surface-muted`, `--admin-text`, `--admin-text-muted`, `--admin-border`, `--admin-hover` |

- در `FrontEnd/postcss/font-scale.cjs` typography scale اعمال می‌شود؛ inline `fontSize`/`fontWeight` و فونت hardcoded ممنوع. از utility/CSS معمول و `luca-*` استفاده کن. opacity/transform عددی از config معتبر برای animation اشکال ندارد. Tailwind config رنگ hex CSS var دارد؛ `hsl(var(--primary-color))` و arbitrary رنگ نادرست نساز؛ برای شفافیت `color-mix(in srgb, var(--token) ..., transparent)`.
- طبق design system، رنگ ثابت برای overlay روی عکس در صورت نیاز کنتراست استثنای مجاز است؛ `luca-dark` فعلی fixed contrast دارد. این استثنا را به متن روی سطح عادی، کارت‌ها، admin یا کل layout گسترش نده. از یک shared media contrast rule/scrim استفاده و با تصاویر روشن/تیره contrast واقعی را بررسی کن. حد WCAG AA برای متن معمول 4.5:1 و متن بزرگ 3:1؛ `TitleOpacity` کمتر از حد خوانایی یک انتخاب admin است، هشدار بده و برای صفر متن معنایی حفظ شود. CTA و controls همیشه contrast مناسب.
- square corners، minimal 1px border، بدون shadow پیش‌فرض؛ نقاط و controls دایره‌ای معنادار مجاز. از gradient تزئینی بی‌ربط، neon، animation سنگین و hardcoded typography بپرهیز. Hero نباید با LUCA ناهمخوان باشد.
- RTL/LTR از layout `dir` و logical properties (`start/end`, `padding-inline`)؛ در هر renderer متن فارسی/انگلیسی، ترتیب کارت/کلیدها، position controls، layout admin و preview را بررسی کن. 
- preview theme واقعی فعال را ارث ببرد؛ هیچ `:root` global برای preview. اگر preview تنظیمات theme آزمایشی هم دارد، طبق الگوی `storefrontPreview.tsx` آن را scoped کن. Theme change نباید Hero type را reset کند و برعکس.

## 7. پنل مدیریت — Hero Display Studio در صفحه ویرایش فعلی

**محل:** همان صفحه/فرم ویرایش `Slide` مربوط به Hero. مسیر دقیق admin قبل از پیاده‌سازی پیدا شود. صفحه جدید CRUD و منوی موازی نساز. طبق `.docs/feature-implementation.md`، CRUD جدید باید از EntityConfig و shared list/form generator پیروی کند؛ اگر editor فعلی تخصصی است امکانات آن را حفظ و در contract فعلی ادغام کن. اگر generic form است، field group و renderer قابل reuse را از backend config اضافه کن، نه یک فرم دستی مستقل.

### 7.1 UX پیشنهادی

```text
┌─────────────────────────────────────────────────────────┐
│ ویرایش هیروی سایت                         وضعیت: فعال   │
│ [ محتوا و لینک‌ها ] [ رسانه‌ها ] [ مدل نمایش Hero ]       │
│                                                         │
│ مدل نمایش (فقط یک مورد)       پیش‌نمایش                   │
│ [کلاسیک] [تمام‌صفحه]          [Desktop] [Mobile]          │
│ [ویدیو]  [پارالاکس]          ┌────────────────────────┐ │
│ [مارکی]  [اسلایدر]           │ همان renderer واقعی    │ │
│ [دو بخشی]                    │ بدون ناوبری/ذخیره     │ │
│                              └────────────────────────┘ │
│ تنظیمات و بنرهای همراه (فقط در multi)                   │
│ اصلی (ثابت) + [انتخاب بنر] [بالا/پایین] [حذف]           │
│ وضعیت اعتبارسنجی رسانه و لینک‌ها                        │
│ [انصراف / بازنشانی]                       [ذخیره]       │
└─────────────────────────────────────────────────────────┘
```

- کارت انتخاب preset به صورت radio group قابل keyboard navigation، thumbnail شماتیک سبک یا CSS preview، label فارسی/انگلیسی، توضیح یک‌خطی، selected border با primary و status قابل خواندن. 3 ستون در desktop در صورت فضای کافی، 2 یا 1 در mobile. کارت‌ها باید واقعاً layout متفاوت را نمایش دهند؛ thumbnail تبلیغاتی گمراه‌کننده نباشد. فقط یک preview فعال (نه هفت video/animation موازی).
- preview desktop/mobile با dimension محدود واقعی یا container-aware؛ تغییر صرف عرض wrapper کافی نیست اگر breakpoint مبتنی بر viewport باشد. روش ترجیحی pure preview adapter با `viewportMode` محدود و CSS container/explicit variants مشترک، یا iframe ایزوله با draft محلی و locale/theme همسان. از query string حاوی draft حساس، API public preview و تزریق HTML پرهیز. اگر iframe استفاده شد origin/message validation و sandbox مناسب و بدون auth leakage. در preview effectها به صورت محدود و بدون navigation، بدون درخواست media غیرضروری. فایل تازه انتخاب‌شده در صورت نیاز با object URL و cleanup پیش‌نمایش شود؛ public URL قبل از Save جعل نشود.
- فرم فعلی upload desktop/mobile، عنوان/توضیح، titleOpacity، لینک‌ها و IsHero را نگه دارد. انتخاب preset این اطلاعات را reset نکند. فقط fields relevant highlight شوند؛ ویدیو در حالت image-only پنهان/غیرفعال با پیام «ویدیو حفظ می‌شود ولی پخش نمی‌شود». هر حذف رسانه فقط با action صریح موجود.
- مدل `video`: نمایش validation برای poster و حداقل یک video. مدل `marquee/carousel`: انتخاب همراه از Slideهای مجاز، نمایش تصویر/عنوان/active status، منع انتخاب primary و duplicate، reorder با drag در صورت shared utility موجود و همیشه دکمه بالا/پایین keyboard-accessible. primary ثابت index صفر. مدل split: هشدار فقدان محتوا؛ preview fallback نشان داده شود.
- ذخیره و انصراف طبق فرم فعلی. انتخاب محلی یا preview تا Save به storefront نرود. dirty state و خطاهای domain/server فارسی/انگلیسی طبق مکانیزم فعلی. save loading، prevent double-submit، success تنها بعد از پاسخ واقعی؛ در failure draft حفظ شود. اگر media upload شکست خورد، فایل قبلی باقی بماند و UI نتیجه جزئی را دقیق بیان کند.
- رکورد inactive: تغییر نوع فقط draft رکورد را عوض کند؛ سایت با فعال‌سازی طبق flow موجود تغییر کند. Hero فعلی و وضعیت انتشار را نشان بده. اگر companion بعداً غیرفعال شده، warning + امکان حذف/جایگزینی؛ در admin list وضعیت غیرمجاز را پنهان نکن.
- labels پیشنهادی: `hero.displayType`, `hero.preview`, `hero.previewDesktop`, `hero.previewMobile`, `hero.items`, `hero.addItem`, `hero.moveUp`, `hero.moveDown`, `hero.pause`, `hero.play`, `hero.previous`, `hero.next`, `hero.validation.*`؛ namespace واقعی را از پروژه پیدا کن. همه accessibility labels و خطاهای جدید ترجمه شوند.

## 8. ابزارها و Performance / Security

- اولویت CSS/Tailwind + native media + React کوچک؛ package فعلی animation/carousel ندارد. Embla فقط در صورت اثبات نیاز Carousel (https://www.embla-carousel.com/)، Motion یا GSAP برای v1 ضروری نیستند. اگر اضافه شد دلیل، version سازگار، bundle delta، lockfile Yarn و dependency audit ثبت شود. npm/yarn را مخلوط نکن.
- `next/image`/`getImageProps` + `picture` مطابق helperهای فعلی؛ `isUploadMediaPath` و `toMediaUrl` را حفظ کن. فقط LCP اصلی high priority/preload، desktop/mobile mutually exclusive؛ دیگر images lazy/low و sizes درست. تصاویر upload که unoptimized هستند را از نظر حجم واقعی بررسی کن؛ optimization pipeline جدید خارج scope مگر لازم و تایید شده.
- LCP هدف 2.5s، CLS هدف <=0.1، INP هدف <=200ms در p75 داده واقعی (اگر در دسترس). Lighthouse آزمایشگاهی proxy است نه تضمین p75/INP؛ baseline و after در شرایط یکسان گزارش شود. هیچ regression جدی در legacy پذیرفته نیست. Carousel/Marquee نباید همه posterها را high priority کند. ویدیو پس از poster و فقط حالت لازم. از scroll handler سنگین، layout thrashing، persistent will-change و interval بدون cleanup پرهیز.
- WAI carousel guidelines: https://www.w3.org/WAI/ARIA/apg/patterns/carousel/ — accessible name، controls، pause، focus؛ WCAG حرکت خودکار بیش از 5s باید امکان توقف داشته باشد مگر استثنای واقعی. prefers-reduced-motion و keyboard برای همه مدل‌ها.
- API admin read/write فقط با role موجود؛ IDها را server validate کن. داده public فقط active/nondeleted، بدون audit/private fields. file validation و path handling مطابق uploader؛ SVG یا HTML/JS غیرمجاز، URLهای unsafe، arbitrary CSS/class/component import ممنوع. DTO محدود و allowlist، request size و خطاهای معتبر. media files را پاک نکن وقتی Slide فقط مدل نمایش تغییر می‌دهد.

## 9. برنامه اجرا و مالکیت

1. **Analysis/Planner:** trace end-to-end Slide، API/DTO/EF/editor/BFF، dependency و design system؛ قرارداد نهایی و migration risk و baseline screenshots. تحلیل بدون edit. Theme explorer + designer: طرح 7 renderer و admin در دو locale و Theme.
2. **Backend implementer:** domain/DTO/repository/commands/queries/controllers و tests، validate type و companion و media و role. Database specialist: مالک migration، EF mapping/index/snapshot با هماهنگی backend؛ همزمان روی DbContext/config یکسان edit نکنند.
3. **Frontend implementer:** بعد از تثبیت قرارداد، pure contract + rendererها و SSR، reuse media helpers، admin field group/preview/reorder و BFF invalidation. مالکیت جدا اگر دو agent استفاده می‌شوند؛ قرارداد مشترک توسط یک نفر. 
4. **Visual QA:** production-like SSR، screenshots Desktop/Tablet/Mobile در هر preset، fa/en، دو palette بسیار متفاوت، فونت و scaleهای min/max، dark fallback، keyboard و network؛ گزارش واقعی با screenshot. API/DB review مستقل و performance/security regression.
5. **Refinement / Final:** اصلاح findings، build/test مجدد، review migration و diff. گزارش فارسی شامل فایل‌های تغییر یافته، agentهای واقعی و model در صورت تایید، test outputs، limitations و migration/deploy instructions. commit/push ممنوع مگر مجوز جدا.

## 10. Acceptance Criteria و تست‌ها (Definition of Done)

### Backend / Database

- [ ] migration روی DB دارای داده قبلی، همه Slideهای قبلی `legacy`، URL/media/IsHero و audit محفوظ؛ HomeSlides untouched؛ snapshot درست.
- [ ] create/read/update قدیمی بدون فیلد جدید همچنان کار می‌کند؛ missing/unknown در frontend fallback امن؛ mutation unknown رد شود.
- [ ] هر 7 type ذخیره، reload و projection عمومی صحیح؛ inactive changes public را تغییر ندهد تا activation.
- [ ] multi: ترتیب پایدار، duplicate/self/missing/inactive/deleted companion و تعداد خارج 1..7 reject؛ clear semantics و حفظ رابطه هنگام رفتن به single؛ تغییر type/order اتمیک.
- [ ] video بدون media معتبر و split بدون محتوای کافی در انتخاب/فعال‌سازی جدید reject؛ داده قدیمی invalid موجب 500 در public نشود.
- [ ] 401/403 برای admin غیرمجاز، not found، media failure/rollback، invalid URL و XSS؛ existing soft delete/activation tests.

### Storefront

- [ ] هر 7 preset در home فقط یک Hero و یک H1؛ first section ثابت؛ بخش‌های بعد، Header، Footer، AdminDock، HomeSlider و sign-in media regression ندارند.
- [ ] legacy pixel/behavior comparison با قبل (520/640px، mobile media، link/opacity، fallback). fullscreen viewport درست؛ video poster و Pause؛ parallax بدون jump؛ marquee loop/fallback؛ carousel swipe/keyboard؛ split RTL.
- [ ] View Source/HTML اولیه حاوی media/title/H1 باشد، بدون JS هم محتوای اصلی و لینک معتبر نمایش داده شود. بدون hydration warning و console error. no slides/API fail → fallback موجود، unknown type → legacy، invalid multi/video/split → fullscreen یا fallback امن.
- [ ] breakpoint 320/360/390/430/768/1024/1440/1920، landscape کوتاه؛ متن بلند فارسی/انگلیسی؛ فونت heading/body و weight extreme، دو active theme و no-active fallback. no horizontal overflow/CTA clipping؛ contrast/focus visible.
- [ ] prefers-reduced-motion و saveData/slow network: poster/static track، بدون ویدیوی غیرضروری؛ offscreen/unmount cleanup؛ pause دستی پایدار؛ هیچ duplicate video دانلود desktop/mobile. carousel inactive focus ممنوع، marquee clone غیرقابل focus، no nested anchors.
- [ ] فقط اولین تصویر متناسب با viewport preload و `sizes` مناسب؛ بررسی Network واقعی. ثبت baseline/after LCP/CLS و bundle/client JS؛ عدم regression جدی.

### Admin / integration

- [ ] همان editor فعلی، 7 کارت انتخاب، preview واقعی desktop/mobile، save/cancel/error/loading، translations fa/en، theme رنگ و typography صحیح. هیچ mutation قبل از Save.
- [ ] تعویض preset فایل‌ها و متن و روابط قبلی را حذف نکند؛ multi reorder و reload؛ نمایش error و retry upload؛ activation/clear existing flows صحیح.
- [ ] پس از save موفق در production-like runtime، `/fa` و `/en` بدون rebuild/restart مدل جدید را نمایش دهند (با cache invalidation؛ در failure fallback ISR بر اساس درخواست بعدی). تغییر Theme از پنل روی همه مدل‌ها بدون rebuild و بدون reset type اثر کند.

### Commands (مطابق toolchain واقعی repo تطبیق بده)

```sh
# Backend: از ریشه solution/project واقعی، پس از discovery
# dotnet build <actual-solution-or-project>
# dotnet test <actual-test-project-or-solution>
# EF migrations add/update فقط با project/startup واقعی و DB ایزوله

# FrontEnd
cd FrontEnd
yarn install --frozen-lockfile  # اگر lockfile موجود و نصب لازم است
yarn tsc --noEmit
yarn build
# yarn start و تست مرورگر production-like؛ Playwright با setup موجود
```

اگر dependency/API/DB یا browser harness در دسترس نیست، دقیقاً کدام test اجرا نشده را گزارش کن؛ صرف نوشتن کد DoD نیست. test runner جدید بدون نیاز اضافه نکن؛ در صورت فقدان harness، تست‌های pure/contract و browser manual با شواهد و برنامه تست مستند ارائه کن.

## 11. منابع سورس و مستندات

لینک‌های زیر مرجع بررسی هستند؛ branch master ممکن است تغییر کند، checkout فعلی مرجع نهایی است.

- [Slider.cs](https://github.com/hamidrezafallahi/luca-dev/blob/master/BackEnd/Domain/Entities/Slider.cs)
- [Home page](https://github.com/hamidrezafallahi/luca-dev/blob/master/FrontEnd/app/%5Blocale%5D/page.tsx)
- [landing.ts](https://github.com/hamidrezafallahi/luca-dev/blob/master/FrontEnd/lib/landing.ts)
- [landingHero.tsx](https://github.com/hamidrezafallahi/luca-dev/blob/master/FrontEnd/components/organisms/landingHero.tsx)
- [heroMedia.tsx](https://github.com/hamidrezafallahi/luca-dev/blob/master/FrontEnd/components/organisms/heroMedia.tsx)
- [locale layout](https://github.com/hamidrezafallahi/luca-dev/blob/master/FrontEnd/app/%5Blocale%5D/layout.tsx)
- [theme.ts](https://github.com/hamidrezafallahi/luca-dev/blob/master/FrontEnd/lib/theme.ts)
- [Tailwind config](https://github.com/hamidrezafallahi/luca-dev/blob/master/FrontEnd/tailwind.config.ts)
- [globals.css](https://github.com/hamidrezafallahi/luca-dev/blob/master/FrontEnd/style/globals.css)
- [package.json](https://github.com/hamidrezafallahi/luca-dev/blob/master/FrontEnd/package.json)
- [AGENTS.md](https://github.com/hamidrezafallahi/luca-dev/blob/master/AGENTS.md)
- [Design system](https://github.com/hamidrezafallahi/luca-dev/blob/master/.docs/frontend-design-system.md)
- [Feature contract](https://github.com/hamidrezafallahi/luca-dev/blob/master/.docs/feature-implementation.md)
- [Landing CMS](https://github.com/hamidrezafallahi/luca-dev/blob/master/.docs/landing-page-cms.md)
- [Agent orchestration](https://github.com/hamidrezafallahi/luca-dev/blob/master/.docs/agent-orchestration.md)

**دستور نهایی برای پیاده‌کننده:** همه موارد نسخه اول را به صورت end-to-end اجرا کن. کارفرما فقط با انتخاب یک مدل در فرم فعلی Hero و Save بتواند ظاهر صفحه اصلی را تغییر دهد، بدون rebuild بعدی و بدون تغییر محتوای نامرتبط. تغییرات Theme، داده قدیمی و UX موجود باید محفوظ بمانند. خروجی را با شواهد تست تحویل بده، نه صرفاً اعلام اتمام.
