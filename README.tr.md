# WhisperX Lite

[English](README.md) · [فارسی](README.fa.md) · **Türkçe**

Videolarınız için altyazı, kendi bilgisayarınızda. Videoları veya ses dosyalarını
pencereye bırakın, **Başlat**’a basın ve Farsça, İngilizce ya da Türkçe `.srt`
altyazılar alın — isterseniz diğer iki dile çevirisiyle birlikte.

* **Gizli.** Her şey bilgisayarınızda çalışır. Hesap yok, yükleme yok, bulut hizmeti
  yok. İnternet yalnızca programları ve modelleri bir kez indirmek için kullanılır.
* **Doğru.** Her dil için (Farsça, İngilizce, Türkçe) o dile göre eğitilmiş modeller,
  müziği ve sessizliği atlayan bir konuşma algılayıcı ve konunuzun terimlerini
  düzelten kendi kelime listeniz.
* **Hızlı.** Mümkün olduğunda ekran kartını kullanır: Windows’ta NVIDIA (CUDA),
  Mac’te Apple Silicon (Metal), Linux’ta Vulkan — yoksa işlemciyi.
* **Windows, macOS ve Linux**, Intel/AMD ve ARM.

![WhisperX Lite](https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/ci-logs/screens/main-tr-dark.png)

---

## İçindekiler

1. [Kurulum](#kurulum)
2. [Kurulum programı ne yapar](#kurulum-programı-ne-yapar)
3. [Uygulamanın kullanımı](#uygulamanın-kullanımı)
4. [Modeller](#modeller)
5. [Kelime listeniz](#kelime-listeniz)
6. [Komut satırı](#komut-satırı)
7. [Güncelleme, model ekleme, kaldırma](#güncelleme-model-ekleme-kaldırma)
8. [Dosyalar nerede tutulur](#dosyalar-nerede-tutulur)
9. [Gizlilik](#gizlilik)
10. [Sorun giderme](#sorun-giderme)
11. [Kaynaktan derleme](#kaynaktan-derleme)
12. [Teşekkürler ve lisanslar](#teşekkürler-ve-lisanslar)

---

## Kurulum

Önerilen modeller için yaklaşık **10 GB** boş disk alanı (daha az model seçerseniz
daha az) ve kurulum sırasında internet bağlantısı gerekir.

### Windows (10 veya 11, x64 veya ARM64)

**Seçenek A — indirme:**

1. [Son sürümü](https://github.com/rahaanet2025/whisperx-lite/releases/latest) açın ve
   `WhisperX-Lite-windows-x64.zip` dosyasını indirin (ARM dizüstü bilgisayarda `-windows-arm64.zip`).
2. Zip dosyasına sağ tıklayın → **Tümünü Ayıkla…**
3. Açılan klasörde **`Install.bat`** dosyasına çift tıklayın. Windows *“Windows
   bilgisayarınızı korudu”* derse **Ek bilgi → Yine de çalıştır**’a tıklayın
   (program ücretli bir sertifikayla imzalanmamıştır).

**Seçenek B — PowerShell’de tek satır:**

```powershell
irm https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/main/install/get.ps1 | iex
```

### macOS (12 Monterey veya daha yeni, Apple Silicon veya Intel)

**Seçenek A — Terminal’de tek satır (en kolayı):**

```bash
curl -fsSL https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/main/install/get.sh | bash
```

**Seçenek B — indirme:**

1. [Son sürümden](https://github.com/rahaanet2025/whisperx-lite/releases/latest)
   `WhisperX-Lite-macos-arm64.tar.gz` (Apple Silicon: M1, M2, M3, M4…) veya
   `WhisperX-Lite-macos-x64.tar.gz` (Intel Mac) dosyasını indirin.
2. Açmak için çift tıklayın.
3. Açılan klasörde **`Install.command`’a sağ tıklayın → Aç → Aç**.
   (Uygulama Apple tarafından onaylanmadığı için ilk seferde düz çift tıklama reddedilir.)

Uygulama **Uygulamalar** (Applications) klasörüne yerleştirilir.

### Linux (x64 veya ARM64; glibc 2.35+, ör. Ubuntu 22.04, Debian 12, Fedora 36 veya daha yeni)

```bash
curl -fsSL https://raw.githubusercontent.com/rahaanet2025/whisperx-lite/main/install/get.sh | bash
```

Ya da `WhisperX-Lite-linux-x64.tar.gz` / `-linux-arm64.tar.gz` dosyasını indirin ve:

```bash
tar -xzf WhisperX-Lite-linux-x64.tar.gz
cd WhisperX-Lite
./Install.sh
```

Ekran kartının kullanılması için Vulkan sürücüsünü kurun (Ubuntu/Debian’da
`sudo apt install mesa-vulkan-drivers libvulkan1`; NVIDIA sürücüsü bunu zaten içerir).
Sürücü yoksa işlemci kullanılır.

Uygulama, uygulamalar menüsünde görünür.

### Otomatik kurulum

Kurulumun tüm seçenekleri komut satırından verilebilir, örneğin:

```bash
./wxl-setup install --dir ~/WhisperX-Lite --models 1,3,7 --yes
```

`--yes` önerilen tüm cevapları sormadan kabul eder.

---

## Kurulum programı ne yapar

Kurulum programı, her adımı yapmadan **önce** açıklayan bir metin penceresidir; her
indirme için hız ve kalan süreyle bir ilerleme çubuğu gösterir ve istediğiniz zaman
durdurup yeniden başlatılabilir — indirmeler kaldığı yerden devam eder.

| Adım | Ne olur |
|---|---|
| 1. Bilgisayarınız | Sistemi, belleği, boş alanı ve ekran kartını kontrol eder; en hızlı motoru seçer. |
| 2. Klasör | Nereye kurulacağını sorar. Önceki bir kurulum bulunur ve **yerinde güncellenir** — sizin hiçbir şeyinizin üzerine yazılmaz. |
| 3. Kelime listesi | Mevcut kelime listenizi korur ya da bir örnekle başlatır. |
| 4. Modeller | Modelleri boyut ve bellek ihtiyacıyla gösterir; bilgisayarınıza uygun olanları işaretler. |
| 5. Ön koşullar | Windows: Microsoft Visual C++ çalışma zamanı (yoksa). Linux: Vulkan sürücüsünü kontrol eder. |
| 6. Motorlar | Sisteminiz için derlenmiş whisper.cpp (konuşma) ve llama.cpp (çeviri) indirilir. |
| 7. ffmpeg | Tüm ses/video biçimlerini okur. Bilgisayarda zaten bir ffmpeg varsa o kullanılır. |
| 8. Konuşma algılayıcı | İnsanların konuştuğu yerleri bulan Silero VAD. |
| 9. Uygulama | Uygulamayı kopyalar ve kısayolları oluşturur (Başlat menüsü + masaüstü / Uygulamalar / uygulamalar menüsü). |
| 10. Modeller | Seçilen modelleri indirir; gerekirse dönüştürüp 8 bite sıkıştırır. |
| 11. Test | Her motoru ve modeli bir kez çalıştırır; böylece başlamadan önce her şeyin çalıştığını bilirsiniz. |

Windows’taki isteğe bağlı Visual C++ çalışma zamanı dışında (Windows onay ister)
hiçbir şey yönetici yetkisi gerektirmez.

---

## Uygulamanın kullanımı

1. **Dosya ekleyin** — videoları, sesleri veya tüm klasörleri pencereye sürükleyin ya
   da **+** düğmesini kullanın. Bir `.srt` dosyası yalnızca düzeltilir ve çevrilir.
2. **Konuşma modelini seçin** — videoda konuşulan dile uygun olanı.
3. **Şu dillere çevir** (isteğe bağlı) — İngilizce, Farsça ve/veya Türkçe’yi işaretleyin.
4. **Başlat**’a basın. Her dosya ilerlemesini gösterir; kuyruk bitene kadar bilgisayar uyumaz.

Altyazılar her videonun yanına (veya seçtiğiniz bir klasöre) `video.srt`,
`video.en.srt`, `video.fa.srt`… olarak kaydedilir.

| Seçenek | Ne yapar |
|---|---|
| Satır uzunluğu | Kısa / Normal / Uzun: altyazı başına en fazla yaklaşık 5, 8 veya 12 saniye. |
| Biçimler | SRT (her yerde çalışır), VTT (web oynatıcıları), TXT (düz metin). |
| Kelimelerimi düzelt | Yanlış duyulan kelimeleri kelime listenizle düzeltir. **Düzenle** listeyi açar. |
| Kelimelerimi modele ipucu ver | Farsça modele hangi özel terimleri bekleyeceğini söyler. Tekrarlanan satırlar görürseniz kapatın. |
| Bitmiş dosyaları atla | Altyazısı olan dosyalar atlanır; yeniden yapmak için sağ tık → **Tekrar yap**. |
| Ekran kartını kullan | Destekleniyorsa çok daha hızlıdır; hata görürseniz kapatın. |

Bir dosyaya sağ tıklayarak *Klasörde göster*, *Altyazıyı aç*, *Tekrar yap* ve *Kaldır*
seçeneklerine ulaşırsınız. **Görünüm** düğmesi açık/koyu temayı, vurgu rengini ve
uygulamanın dilini (English, فارسی, Türkçe) değiştirir.

---

## Modeller

| No | Ad | Dil | Boyut | Bellek | Not |
|---|---|---|---|---|---|
| 1 | Persian givia turbo | Farsça | 3,2 GB indirme → 0,9 GB | 2 GB | Farsça için en doğru |
| 2 | Persian Gholizadeh turbo | Farsça | 3,2 → 0,9 GB | 2 GB | ikinci görüş |
| 3 | English TheWhisper turbo | İngilizce | 3,2 → 0,9 GB | 2 GB | İngilizce için en doğru |
| 4 | English Parakeet v3 | İngilizce | 0,7 GB | 1,5 GB | çok hızlı |
| 5 | Turkish Whisper large-v3 | Türkçe | 3,1 → 1,6 GB | 2,5 GB | Türkçe için en doğru |
| 6 | Turkish Whisper turbo | Türkçe | 0,9 GB | 1,5 GB | daha hızlı |
| 7 | Hy-MT3 7B | çeviri | 5,2 GB | 6,5 GB | en iyi çeviri |
| 8 | Hy-MT3 1.8B | çeviri | 1,9 GB | 2,5 GB | daha hafif çeviri |

“Bellek”, ekran kartı kullanıldığında ekran kartı belleği, aksi halde normal bellektir.
Kurulum, bilgisayarınızın olanaklarına göre model önerir. Modelleri daha sonra
ekleyebilir veya kaldırabilirsiniz. Başka herhangi bir whisper.cpp modeli de çalışır:
`.bin` dosyasını `models` klasörüne koyun ve `<Language> <ad>.bin` olarak adlandırın,
örneğin `Turkish benim-modelim.bin`.

---

## Kelime listeniz

Kelime listesi, konuşma modellerinin sık yanlış yazdığı kelimeleri düzeltir — adlar,
teknik terimler, alanınızın kelimeleri. Liste **sizindir**: kurulum onu asla değiştirmez
ve bu deponun parçası değildir (depoda yalnızca nötr bir örnek vardır).

Her satırda bir kural:

```text
yanlış yazım | başka bir yanlış yazım => doğru metin
```

* `=>?` bir tahmini işaretler: yine değiştirilir, ama kontrol edebilmeniz için günlükte listelenir.
* Metnin en başındaki veya sonundaki boşluk `\s` olarak yazılır.
* Kurallar yukarıdan aşağıya uygulanır; `#` ile başlayan satırlar yok sayılır.
* Kurallarla yazıyla yazılmış sayılar rakama da çevrilebilir.
* Dosyayı UTF-8 olarak kaydedin.

Listeyi uygulamadaki **Düzenle** düğmesiyle açın. Başka bir bilgisayara taşımak için
dosyayı kopyalayın (bkz. [Dosyalar nerede tutulur](#dosyalar-nerede-tutulur)); kurulum da
içe aktaracağınız bir liste olup olmadığını sorar.

---

## Komut satırı

Kurulum programı aynı zamanda bir komut satırı aracıdır:

```text
wxl-setup install    [--dir DIR] [--models 1,3,7] [--yes]
wxl-setup transcribe [--model NAME] [--translate en,fa,tr] [--out DIR] [--cpu] [--no-fix] FILES...
wxl-setup fix        FILE.srt...            # only apply the word list
wxl-setup convert    HF_FOLDER OUT.bin      # Hugging Face Whisper -> whisper.cpp
wxl-setup uninstall  [--all]
wxl-setup selftest
wxl-setup version
```

Örnek: `wxl-setup transcribe --model "Turkish Whisper large-v3" --translate en ~/Videos/*.mp4`

---

## Güncelleme, model ekleme, kaldırma

* **Güncelleme:** daha yeni bir sürümün kurulumunu (ya da tek satırlık komutu yeniden)
  çalıştırın. Kurulumunuzu bulur ve yalnızca değişenleri günceller. Ayarlar, modeller
  ve kelime listeniz korunur.
* **Model ekleme:** uygulamada **Model ekle veya güncelle…**’ye tıklayın (kurulumu açar).
* **Kaldırma:** `wxl-setup uninstall` uygulamayı, motorları ve modelleri kaldırır; ayarlarınızı
  ve kelime listenizi korur. `wxl-setup uninstall --all` bunları da kaldırır.

---

## Dosyalar nerede tutulur

| Ne | Windows | macOS | Linux |
|---|---|---|---|
| Uygulama, motorlar, modeller | `%LOCALAPPDATA%\WhisperX-Lite` | `~/WhisperX-Lite` (uygulama `~/Applications` içinde) | `~/.local/share/whisperx-lite` |
| Ayarlar, kelime listesi | `%APPDATA%\WhisperX Lite` | `~/Library/Application Support/WhisperX Lite` | `~/.config/whisperx-lite` |

(Kurulum sırasında başka bir klasör seçebilirsiniz. Windows’ta yalnızca İngilizce
harfler içeren bir klasör adı kullanın; konuşma motoru diğerlerini açamaz.)

---

## Gizlilik

* Ses, video, altyazı, çeviri ve kelime listeniz **bilgisayarınızdan asla çıkmaz**.
* Uygulama hiçbir ağ bağlantısı kurmaz. Çevirmen, yalnızca `127.0.0.1` (kendi
  bilgisayarınız) üzerinde dinleyen yerel bir program olarak çalışır.
* Kurulum yalnızca şuralardan indirir: GitHub (bu projenin sürümleri, whisper.cpp,
  llama.cpp, ffmpeg derlemeleri), Hugging Face (modeller), gyan.dev (Windows için ffmpeg)
  ve Microsoft (Visual C++ çalışma zamanı). Analiz yok, telemetri yok.
* Programlar bu depodan GitHub Actions ile derlenir; derleme günlükleri ve sağlama
  toplamları (`SHA256SUMS.txt`) her sürümle yayımlanır.

---

## Sorun giderme

**İndirmeler başarısız oluyor veya çok yavaş.** Kurulumu yeniden çalıştırın — indirmeler
kaldığı yerden devam eder. Bulunduğunuz yerde `huggingface.co` engelliyse bir VPN
kullanın veya model indirmelerini bir yansıya yönlendirin:

```bash
HF_ENDPOINT=https://hf-mirror.com ./wxl-setup install        # macOS / Linux
```
```powershell
$env:HF_ENDPOINT="https://hf-mirror.com"; .\wxl-setup.exe install   # Windows
```

**“Bazı parçalar eksik.”** Kurulumu yeniden çalıştırın; eksik olanı onarır.

**Ekran kartıyla ilgili hatalar.** *Ekran kartını kullan*’ı kapatın. Windows’ta NVIDIA
sürücüsünü güncelleyin; Linux’ta Vulkan sürücüsünü kurun.

**Farsça altyazılarda tekrarlanan satırlar.** *Kelimelerimi modele ipucu ver*’i kapatın
veya diğer Farsça modeli deneyin.

**macOS uygulamanın “hasarlı” olduğunu veya “açılamadığını” söylüyor.** Terminal’de bir kez çalıştırın:
`xattr -dr com.apple.quarantine ~/Applications/"WhisperX Lite.app"`

**Başka bir şey.** Günlüğü açın (araç çubuğundaki liste düğmesi) veya
`wxl-setup selftest` çalıştırın ve gösterdiğiyle bir issue açın.

---

## Kaynaktan derleme

Gerekenler: .NET 8 SDK, Pillow ile Python 3.

```bash
python3 tools/make_assets.py          # vocabulary, icons and fonts (downloaded and checked)
dotnet publish src/Setup -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o out
dotnet publish src/App   -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o out/app
./out/wxl-setup selftest
```

Sisteminizin çalışma zamanı kimliğini kullanın: `win-x64`, `win-arm64`, `osx-arm64`,
`osx-x64`, `linux-x64`, `linux-arm64`. `build` iş akışı aynısını her sistem için yapar,
ekran görüntüleri alır ve sürümü oluşturur; `engines` iş akışı macOS ve Linux için
whisper.cpp’yi derler.

| Klasör | İçerik |
|---|---|
| `src/Core` | Motor hattı, altyazılar, kelime listesi, çevirmen, model dönüştürücü (arayüzsüz) |
| `src/Setup` | `wxl-setup`: kurulum ve komut satırı aracı |
| `src/App` | Masaüstü uygulaması (Avalonia) |
| `tests/Screens` | Ekran görüntüleri için uygulamayı ekransız çizer |
| `install` | Tek satırlık kurulumlar |
| `tools` | Git’te tutulmayan dosyaları üretir |

---

## Teşekkürler ve lisanslar

WhisperX Lite [MIT lisansı](LICENSE) ile yayımlanmıştır. Şu projelerin üzerine kuruludur:

| Proje | Kullanım | Lisans |
|---|---|---|
| [whisper.cpp](https://github.com/ggml-org/whisper.cpp) | konuşma motoru | MIT |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) | çeviri motoru | MIT |
| [OpenAI Whisper](https://github.com/openai/whisper) | model tasarımı, tokenizer | MIT |
| [Silero VAD](https://github.com/snakers4/silero-vad) | konuşma algılayıcı | MIT |
| [Hy-MT3](https://huggingface.co/tencent) | çeviri modelleri | model sayfasına bakın |
| Konuşma modelleri (givia, MohammadGholizadeh, TheStageAI, NVIDIA Parakeet) | konuşma tanıma | her modelin sayfasına bakın |
| [FFmpeg](https://ffmpeg.org) | ses ve video okuma | LGPL/GPL (ayrıca indirilir) |
| [Avalonia](https://avaloniaui.net) | kullanıcı arayüzü | MIT |
| [Vazirmatn](https://github.com/rastikerdar/vazirmatn) | Farsça yazı tipi | OFL 1.1 |
| [Inter](https://rsms.me/inter/) | Latin yazı tipi | OFL 1.1 |

Modeller yazarlarının sayfalarından indirilir ve kendi lisanslarını korur.
