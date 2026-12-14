# Portal AI Host: panduan pengguna

Portal AI Host menjalankan model AI di PC kamu dan membagikannya ke aplikasi Portal kamu. Pertanyaan dan file kamu tetap ada di
mesin kamu sendiri. Panduan ini menjelaskan setiap bagian aplikasi, fungsi pengaturan yang tersedia, dan apa yang harus dilakukan saat ada masalah.

Tempat yang memerlukan gambar ditandai dengan `[screenshot: ...]`.

## Yang disertakan dalam versi Store

- Unduh dan jalankan model obrolan dan teks di PC Anda, dengan anggaran memori dan penempatan (kartu grafis, memori, atau prosesor).
- Bagikan model itu ke aplikasi Portal di PC ini, dengan permintaan izin untuk setiap aplikasi.
- Tab HomeLab yang memeriksa apakah server dan perangkat di rumah Anda merespons, serta halaman Aplikasi untuk aplikasi pendamping Portal.
- Pasangkan perangkat lain di jaringan rumah Anda dan gunakan model dari PC ini lewat laptop.
- Halaman Perangkat: menjeda perangkat, batas harian, jam tenang, model mana yang boleh dipakai masing-masing perangkat, mode gaming.
- Dua model sekaligus untuk perangkat tepercaya.
- Notifikasi, laporan crash (aktif secara default, bisa dimatikan), dan data Anda tetap tersimpan di mesin Anda sendiri.

- Pembuatan gambar dan video, output MP4 dan penggabungan klip, serta peningkatan resolusi video, di PC Intel dan AMD (x64).
- Suara: ucapan ke teks, jawaban lisan, dan suara baru yang dibuat dari rekaman singkat, hanya jika pembicaranya sudah setuju.
  Suara membutuhkan PC Intel atau AMD (x64).
- Kunci akses relay (bagian 13), sekarang setelah layanan relay diperbarui.

**Belum tersedia di PC Arm:** pembuatan gambar dan video, alat video, dan suara. Model obrolan dan berbagi berfungsi seperti di PC mana pun.
Suara dalam video MP4 memakai encoder audio yang sudah tersedia bersama Windows; kalau PC Anda tidak memilikinya, tambahkan Windows Media
Feature Pack di Pengaturan > Sistem > Fitur opsional.

**Mencari di pustaka foto berdasarkan makna:** aplikasi yang memakai Host bisa memintanya mendeskripsikan gambar dan kata dalam satu ruang bersama, jadi pustaka foto bisa dicari berdasarkan isi fotonya, dalam banyak bahasa. Ini hanya terjadi di PC ini dan membutuhkan PC Intel atau AMD (x64).

## Daftar isi

1. [Mulai cepat](#1-mulai-cepat)
2. [Persyaratan sistem, instal, perbarui, copot pemasangan](#2-persyaratan-sistem-instal-perbarui-copot-pemasangan)
3. [Menjelajahi aplikasi](#3-menjelajahi-aplikasi)
4. [Model](#4-model)
5. [Aplikasi dan izin](#5-aplikasi-dan-izin)
6. [Coba](#6-coba)
7. [Pengaturan performa](#7-pengaturan-performa)
8. [Notifikasi](#8-notifikasi)
9. [Mengizinkan perangkat lain menggunakan PC ini](#9-mengizinkan-perangkat-lain-menggunakan-pc-ini)
10. [Perangkat di PC ini](#10-perangkat-di-pc-ini)
11. [Kontrol model dan dua model sekaligus](#11-kontrol-model-dan-dua-model-sekaligus)
12. [Menggunakan PC rumah Anda dari laptop (mode klien)](#12-menggunakan-pc-rumah-anda-dari-laptop-mode-klien)
13. [Dari luar rumah: relay dan kunci akses relay](#13-dari-luar-rumah-relay-dan-kunci-akses-relay)
14. [Privasi dan laporan crash](#14-privasi-dan-laporan-crash)
15. [Tempat data Anda disimpan, pencadangan, dan penghapusan](#15-tempat-data-anda-disimpan-pencadangan-dan-penghapusan)
16. [Pintasan keyboard](#16-pintasan-keyboard)
17. [Pemecahan masalah dan FAQ](#17-pemecahan-masalah-dan-faq)
18. [Akan datang nanti](#18-akan-datang-nanti)
19. [Dukungan](#19-dukungan)

---

## 1. Mulai cepat

1. Instal Portal AI Host dari Microsoft Store, lalu buka aplikasinya.
2. Jendela selamat datang akan memeriksa PC Anda (memori, kartu grafis, ruang disk kosong) dan merekomendasikan satu model. Pilih
   **Mulai dengan pengaturan yang direkomendasikan**, atau **Unduh** kalau ingin memilih model sendiri. **Pilih nanti** akan melewati langkah ini.
3. Cari ikon baki di dekat jam. Portal AI Host menunggu di sana dengan diam-diam. Klik ikon itu untuk melihat status singkat.
4. Buka **Coba** dan ajukan pertanyaan singkat untuk memastikan modelnya berfungsi.
5. Pertama kali sebuah aplikasi Portal ingin memakai AI, akan muncul permintaan untuk mengizinkan atau menolak.

[screenshot: jendela selamat datang dengan model yang direkomendasikan]

Kalau di laptop Anda lebih baik memakai AI dari PC rumah, pilih **Gunakan PC rumah saya** di jendela selamat datang. Lihat
[bagian 12](#12-menggunakan-pc-rumah-anda-dari-laptop-mode-klien).

**Gratis atau berbayar:** Portal AI Host gratis. Tidak perlu akun, login, atau pembelian untuk fitur mana pun dalam panduan ini.

---

## 2. Persyaratan sistem, instal, perbarui, copot pemasangan

### Persyaratan

| | Minimum | Disarankan |
|---|---|---|
| Windows | Windows 11 (21H2, build 22000) atau yang lebih baru, x64 atau Arm64 | Sama |
| Memori | 8 GB | 16 GB atau lebih (32 GB atau lebih untuk model besar) |
| Grafis | Tidak ada (model lalu berjalan pada prosesor, yang lebih lambat) | Kartu grafis Vulkan dengan memori video 8 GB atau lebih (AMD, NVIDIA, atau Intel) |
| Ruang disk bebas | 5 GB | 25 GB |

Setiap model berukuran 2 hingga 20 GB. PC Arm64 menjalankan model pada prosesor. Koneksi internet hanya diperlukan untuk
mengunduh model dan untuk relay; setelah model ada di PC Anda, model itu bisa bekerja offline.

### Instal

Instal dari Microsoft Store. Tidak ada lagi yang dibutuhkan: tanpa Python, tanpa command line, tanpa perangkat lunak lain. Mesin AI
adalah bagian dari aplikasi ini.

### Mulai saat Windows dimulai

**Pengaturan > Umum > Mulai saat Windows dimulai** (bawaan: nonaktif, kecuali pada jendela sambutan yang punya opsi "Mulai dengan
pengaturan yang direkomendasikan", yang mengaktifkannya). Saat aktif, Portal AI Host menunggu di baki setelah Anda masuk, jadi
aplikasi bisa langsung menggunakannya.
- Jika sakelar itu menyatakan hanya tersedia di aplikasi yang terpasang, berarti Anda menjalankan salinan pengembangan.
- Jika Anda mematikannya di Task Manager (Startup apps), aktifkan kembali di sana.
- Jika organisasi Anda yang mengaturnya, sakelar tersebut terkunci.

### Perbarui

Store memperbarui aplikasi ini. Setelah pembaruan, **Yang baru** terbuka satu kali. Anda bisa membukanya lagi dari menu aplikasi.
Model tetap di tempatnya di setiap pembaruan.

### Copot pemasangan

Hapus aplikasi ini di **Pengaturan Windows > Aplikasi**. Model di folder bawaan tersimpan di dalam data aplikasi itu sendiri dan
ikut terhapus bersamanya. Folder model khusus yang Anda pilih tidak tersentuh. Lihat
[bagian 15](#15-tempat-data-anda-disimpan-pencadangan-dan-penghapusan) sebelum mencopot pemasangan jika Anda ingin menyimpan sesuatu.

---

## 3. Menjelajahi aplikasi

Bagian kiri mencantumkan halaman-halaman ini. Saat jendela sempit, daftar ini tersembunyi di balik tombol menu.

| Halaman | Kegunaannya | Pintasan |
|---|---|---|
| Beranda | Status, model yang aktif, penggunaan memori, aplikasi yang sedang memakai AI | Ctrl+1 |
| Model | Mengunduh, memakai, dan menghapus model. Dua tab: **Model** dan **Unduhan** | Ctrl+2 |
| Perangkat dan aplikasi | Mengizinkan atau menghapus aplikasi Portal, menjeda aplikasi, dan mengatur prioritas | Ctrl+3 |
| Perangkat PC ini | Laptop dan ponsel yang dipasangkan dengan PC ini (lihat [bagian 10](#10-perangkat-di-pc-ini)) | Ctrl+4 |
| Coba | Mengajukan satu pertanyaan singkat ke model | Ctrl+5 |
| HomeLab | Apakah server di rumah saya berjalan? (lihat [HomeLab](#homelab-apakah-layanan-rumah-saya-aktif)) | |
| Aplikasi | Menemukan dan membuka aplikasi pendamping Portal yang berfungsi dengan Host | |
| Pengaturan | Semua hal yang bisa dikonfigurasi | Ctrl+, |
| Tentang | Versi, lisensi, dan umpan balik | F1 |

Menu aplikasi berisi Pengaturan, Pintasan keyboard, Yang baru, dan Tentang.

**Tab Unduhan.** Model yang sedang kamu unduh, serta unduhan yang sudah selesai atau gagal, ada di tab **Unduhan** pada
halaman Model, jadi Beranda tetap fokus pada apa yang sedang berjalan. Lencana kecil di tab itu menandakan ada proses
yang sedang berlangsung.

**Halaman Aplikasi.** Mencantumkan aplikasi pendamping Portal yang terpasang di PC ini, lengkap dengan tombol untuk
membuka masing-masing aplikasi, dan menyarankan aplikasi yang belum kamu punya. **Muat ulang** memeriksa kembali, dan
**Pulihkan saran yang ditutup** mengembalikan saran yang pernah kamu tutup.

**Pengaturan** terbuka di halaman beranda berisi kartu status langsung dan kotak pencarian, lalu daftar singkat topik:
AI di PC ini, Kecepatan dan memori, Model dan penyimpanan, Perangkat lain, Tampilan dan nuansa, Privasi, Berfungsi
dengan, dan Akses alat. Opsi yang jarang dipakai berada di bawah **Penyetelan lanjutan**, dan setiap topik punya tombol
**Pulihkan default**. Nama lama yang dipakai dalam panduan ini setara dengan topik-topik tersebut: Performa ada di
bawah Kecepatan dan memori, Tampilan ada di bawah Tampilan dan nuansa, serta Umum, Notifikasi, dan pengaturan Sistem
bisa ditemukan lewat kotak pencarian.

**Bilah pembaruan.** Pada versi Store, bilah di bagian atas memberi tahu saat Microsoft Store punya versi yang lebih
baru, lengkap dengan tombol yang membuka halaman Store. Tutup bilah itu untuk menyembunyikannya. Tidak ada apa pun yang
diunduh atau dipasang oleh aplikasi itu sendiri.

**Beranda** menunjukkan apakah AI Siap, Sibuk menjawab, Sedang menyiapkan model, Istirahat (model akan bangun saat ada aplikasi yang
memintanya), atau belum punya model. **SAAT INI** menunjukkan aplikasi mana yang sedang mendapat jawaban dan kira-kira berapa kata
per detik. Bagian ini juga menampilkan berapa banyak memori dan memori grafis yang dipakai model, serta tombol **Muat sekarang** /
**Bongkar sekarang**. **HARI INI** menghitung permintaan dari setiap aplikasi. Kartu status kesehatan menampilkan "Semua baik" atau
mendaftar hal yang perlu diperhatikan, masing-masing dengan perbaikan sekali klik seperti Muat model, Mulai ulang mesin, Periksa
berkas, atau Buka pengaturan performa.

[screenshot: Halaman Beranda saat sebuah aplikasi sedang memakai model]

Ikon baki sistem membuka pop-up kecil: model, memori, permintaan terakhir, dan antrean, lengkap dengan **Buka aplikasi** dan
**Bongkar model**.

[screenshot: pop-up baki sistem]

Jika program host tidak berjalan, Beranda menyediakan tombol **Mulai Portal AI Host**. Jika program itu tertutup sendiri lebih dari
sekali, bilah **Mode aman** memberi tahu bahwa program dijalankan dengan pengaturan yang lebih hati-hati. Aplikasi Anda tetap
berfungsi; mulai ulang PC jika hal ini terus terjadi.

---

## 4. Model

Model adalah AI yang mengerjakan tugasnya. **Model** (Ctrl+2) menampilkan daftar model yang Anda punya dan yang bisa Anda tambahkan.

### Model yang direkomendasikan

Saat pertama kali dijalankan dan di halaman Beranda, aplikasi merekomendasikan "model terbaik untuk PC ini" beserta alasan sederhana, berdasarkan memori, memori grafis, dan ruang disk kosong Anda.
Ketika model yang lebih baik tersedia, sebuah bilah menampilkan **Model yang lebih baik tersedia**.
Model yang Anda pakai sekarang tetap ada sampai yang baru siap, dan Anda yang menentukan kapan menghapus yang lama.

### Mengunduh model

1. Buka **Model**. Pilih model di bagian **Model yang bisa Anda tambahkan**.
2. Tekan **Unduh**. Sebuah bilah menampilkan progres dan sisa waktu.
3. **Jeda** dan **Lanjutkan** kapan saja. **Hentikan** membuang bagian yang sudah terunduh (setelah konfirmasi).
4. Host memeriksa berkas yang terunduh sebelum memakainya.
5. Kalau sudah selesai, tekan **Gunakan model ini**.

Progres setiap unduhan ditampilkan di tab **Unduhan** pada halaman Model. Unduhan bisa dilanjutkan setelah restart dan diperiksa berkas demi berkas. Sebuah unduhan butuh ruang disk kosong yang cukup; kalau tidak cukup,
halaman itu memberi tahu berapa kekurangannya dan menawarkan **Ubah folder di Pengaturan**. PC dijaga agar tetap terjaga selama unduhan berlangsung
(Pengaturan > Performa, aktif secara default).

[screenshot: Halaman Model dengan unduhan yang sedang berlangsung]

Model yang ditandai "Model ini mungkin terlalu besar untuk PC ini" tetap bisa diunduh, tetapi mungkin berjalan lambat atau tidak muat.

### Rincian, Periksa berkas, Unduh ulang, Hapus

- **Rincian** menunjukkan untuk apa model itu cocok, hal-hal yang perlu diingat, memori yang dibutuhkannya, lisensinya, kapan terakhir
  digunakan, dan berapa ruang yang dipakainya.
- **Periksa berkas** memeriksa ulang model di disk. Ini tidak pernah menghapus apa pun. Model yang rusak ditandai **Rusak**.
- **Unduh ulang** (untuk model yang rusak) menghapus salinan yang rusak dan mengunduhnya lagi. Tidak ada hal lain yang dihapus.
- **Hapus** mengeluarkan model dari PC ini setelah konfirmasi yang memberi tahu berapa ruang yang dibebaskannya. Jika model sedang dipakai,
  host terlebih dahulu memuat turunnya lalu bertanya mau memakai apa berikutnya. Hanya berkas yang diunduh host yang dihapus.

### Menambahkan model Anda sendiri

**Tambah model** memungkinkan Anda memilih berkas `.gguf`. Host membuat salinannya sendiri di folder model. Berkas asli Anda
tidak pernah diubah atau dipindahkan. Barisnya ditandai **Ditambahkan oleh Anda**, dan host tidak bisa memperkirakan berapa memori yang
dibutuhkannya, jadi coba saja dan lihat. **Hapus** pada model seperti ini hanya menghapus salinan milik host.

### Memakai model yang sudah ada di PC ini (langsung di tempat, hanya-baca)

Portal AI Host juga bisa menemukan model `.gguf` yang sudah Anda punya di aplikasi lain tanpa menyalinnya:

- **Pemeriksaan otomatis saat startup:** pemeriksaan cepat di latar belakang (hingga 3 detik) mencari di lokasi yang dikenal untuk Ollama, LM Studio,
  cache Hugging Face, Jan, GPT4All, ComfyUI, dan semua folder yang Anda tambahkan. Model yang ditemukan menampilkan lencana sumber (misalnya
  **Dari Ollama** atau **Dari LM Studio**).
- **Cari model:** di halaman **Model**, fitur ini memindai drive Anda untuk file `.gguf` dan `.safetensors` berukuran minimal
  100 MB (hingga 60 detik, dengan bilah progres dan tombol **Batal**). Windows, Program Files, `$Recycle.Bin`, folder
  sistem, dan placeholder cloud OneDrive dilewati.
- **Pilih folder** dan **Pengaturan > Model > Folder model lainnya:** pilih satu folder untuk dipantau modelnya, atau lihat dan
  hapus folder yang dipantau lewat Pengaturan.
- **Hanya-baca dan di tempat:** file yang ditemukan tidak pernah disalin, dipindahkan, diganti nama, diubah, atau dihapus. Format yang
  tidak didukung (misalnya `.safetensors` atau file `.gguf` khusus diffusion) ditampilkan abu-abu dengan alasannya di tooltip. Jika sebuah file
  hilang dari disk, file itu ditandai **Hilang**; memilih **Hapus dari daftar** hanya membuat path-nya tidak lagi diingat.
### Preset LoRA dan Cepat (Lightning)

- **Filter LoRA:** Di **Model**, pilih chip filter **LoRA** untuk melihat adapter LoRA. File LoRA lokal
  (`.safetensors`, `.ckpt`, `.pt`) yang ada di folder `loras` Anda (Host `<models>\loras` dan ComfyUI `models\loras`)
  ditampilkan hanya-baca di tempat tanpa menyalin, memindahkan, atau mengubah file aslinya.
- **Pencocokan model dasar:** Setiap LoRA mencatat keluarga model dasar yang menjadi targetnya (misalnya `SDXL`, `Wan 2.1`, `Wan 2.2`,
  atau `Qwen-Image`). Job pembuatan gambar dan video mendukung hingga 8 LoRA dengan kekuatan `0.0`–`2.0` dan memblokir
  pasangan model dasar yang tidak cocok dengan menampilkan error sebelum job dijalankan.
- **Preset Cepat (Lightning):** Model gambar dan video yang didukung menampilkan toggle **Cepat (Lightning)** di **Model**, dan
  job gambar/video menerima `speed_preset: "fast_lightning"`. Menggunakan `speed_preset: "fast_lightning"` mengatur steps dan CFG
  ke nilai yang terdokumentasi untuk LoRA tersebut (4 steps, CFG 1.0, sampler `euler` untuk SDXL, Wan 2.1, dan Wan 2.2; plus Qwen-Image
  di build Personal) dan melampirkan LoRA Lightning yang cocok saat ditemukan di folder `loras` Anda.
- **Lisensi Store vs Personal:** Entri katalog dan preset non-komersial atau berlisensi tidak jelas (seperti Qwen-Image
  Lightning di bawah Qwen Research License) hanya tersedia di build Personal dan dikecualikan dari katalog build Store
  serta preset Lightning; file LoRA yang ditemukan secara lokal tetap terlihat dalam mode hanya-baca.

### Bebaskan ruang

**Bebaskan ruang** menampilkan sisa-sisa yang dibuat oleh aplikasi ini sendiri: unduhan yang belum selesai dan tidak sedang dilanjutkan, salinan lama yang tertinggal setelah
Anda memindahkan model, dan model yang rusak menurut pemeriksaan. Anda mengonfirmasi dulu sebelum ada yang dihapus. Model yang Anda pakai dan file yang
Anda tambahkan sendiri tidak pernah ditampilkan. Unduhan yang belum selesai dan masih bisa Anda lanjutkan disimpan selama sepekan.

### Folder model dan memindahkan model Anda

**Pengaturan > Folder model** menentukan lokasi unduhan baru. Biarkan kosong untuk memakai folder bawaan; ketik path lengkap seperti
`D:\Models` lalu tekan Enter. Model yang sudah diunduh tidak dipindahkan atau dihapus. Model tetap berada di tempatnya dan tetap terdaftar.
Untuk memindahkannya, setujui **Pindahkan model saya ke sana**. Model disalin, diperiksa, dan baru setelah itu salinan lama dihapus.
Model yang sedang dipakai akan dilepaskan selama proses ini berjalan, dan **Batalkan pemindahan** membuat semuanya tetap di tempat semula.

### Anggaran memori dan batangnya

Batang **Anggaran memori** di halaman Model menunjukkan RAM dan memori grafis: berapa banyak yang dipakai model yang dimuat, berapa banyak yang
dicadangkan saat sebuah model dimuat, dan berapa banyak yang bebas dibandingkan batas Anda (lihat
[bagian 7](#7-pengaturan-performa)). Pemuatan yang akan melewati batas memori Anda ditolak dengan alasan yang jelas sebelum
apa pun dihentikan.

[screenshot: batang Anggaran memori dengan dua model yang dimuat]

### Penempatan: kartu grafis, memori, atau hanya prosesor

Tempat sebuah model dijalankan ditentukan oleh **Pengaturan > Performa > Jalankan di** (Otomatis, Kartu grafis, Prosesor). Model yang
tidak muat di kartu grafis dijalankan sebagian pada prosesor (lebih lambat). Lihat juga penempatan per model di
[bagian 11](#11-kontrol-model-dan-dua-model-sekaligus), yang mencakup **Hanya prosesor**.

### Batas dan gratis versus berbayar

- Semua model dalam daftar bebas digunakan untuk keperluan komersial (lisensi Apache 2.0 atau MIT); setiap model menampilkan lisensinya sendiri.
- Model diunduh dari halaman penerbitnya di Hugging Face. Host hanya menerima daftar model yang tepercaya dan ditandatangani.
  Jika daftar itu tidak bisa dimuat, sebuah batang menampilkan **Daftar model tidak tersedia**; model yang sudah ada di PC ini tetap berfungsi.

### Pemecahan masalah

- *Tidak ada model yang terdaftar untuk diunduh:* periksa koneksi internet Anda dan tekan **Coba lagi** di Beranda.
- *Unduhan terhenti:* tekan **Lanjutkan**; jika ruang bebas kurang, bebaskan beberapa ruang atau ganti folder.
- *Model "mungkin terlalu besar":* pilih yang lebih kecil, atau turunkan beban di Pengaturan > Performa.

---

## 5. Aplikasi dan izin

Buka **Perangkat dan aplikasi** (Ctrl+3).

- **Menunggu jawaban Anda:** aplikasi yang meminta menggunakan AI muncul di sini sekaligus sebagai prompt ("Izinkan Voice Portal
  menggunakan AI di PC ini?"). Pilih **Izinkan**, **Jangan izinkan**, atau **Putuskan nanti**. Prompt itu menunjukkan apakah aplikasi tersebut
  Aplikasi Portal terverifikasi, aplikasi terpasang yang bukan aplikasi Portal, atau tidak terverifikasi (kalau tidak terverifikasi, prompt
  menyebutkan dari mana aplikasi itu dijalankan; izinkan hanya jika Anda sendiri yang menjalankannya).
- **Aplikasi yang dapat menggunakan host AI Anda:** setiap aplikasi yang diizinkan menampilkan jumlah permintaan hari ini dan kapan
  terakhir digunakan.
  - **Jeda** menolak permintaan baru sampai Anda melanjutkan; aplikasi tetap menyimpan aksesnya.
  - **Prioritas** (Tinggi, Normal, Rendah) menentukan siapa yang lebih dulu ketika beberapa aplikasi meminta sekaligus. Permintaan interaktif
    didahulukan sebelum pekerjaan batch, dan permintaan yang menunggu lama akan naik sehingga aplikasi berprioritas rendah tidak pernah
    terabaikan.
  - **Cabut akses** menghentikan aplikasi sampai Anda mengizinkannya lagi. **Batalkan** muncul sebentar.

Aplikasi harus meminta izin sebelum bisa menggunakan host. Host hanya mendengarkan di PC ini kecuali Anda mengaktifkan berbagi dengan
perangkat lain (bagian 9).

[screenshot: Halaman Perangkat dan aplikasi dengan satu aplikasi yang menunggu dan satu aplikasi yang diizinkan]

Pengembang: host menyediakan API lokal yang kompatibel dengan OpenAI di `http://127.0.0.1:41870` (chat completion dengan streaming,
embeddings, daftar model). Lihat `api-v1.md`.

**Tempat penyimpanan:** aplikasi yang diizinkan beserta token-nya disimpan di folder data host, dilindungi untuk pengguna Windows Anda.
Menghapus akses sebuah aplikasi sekaligus menghapus token-nya.

### Akses alat

Akses alat memungkinkan skrip, editor, atau program baris perintah di PC ini menggunakan AI di sini tanpa melalui aplikasi. Fitur ini
mati secara default. Buka **Pengaturan > Akses alat**, aktifkan, lalu pilih **Buat token**. Periksa nama dan batasannya (apa yang boleh
dilakukan token dan, jika mau, kapan token berhenti berfungsi), lalu buat. Token hanya ditampilkan sekali, jadi salin ke alat tersebut.
Token hanya berfungsi di PC ini, tidak pernah dari perangkat lain. **Cabut** langsung menghentikan alat tersebut; token tetap ada di
daftar, tetapi berwarna abu-abu.

### Berfungsi dengan

Berfungsi dengan memungkinkan aplikasi ini memakai model dari aplikasi lain yang sudah berjalan di PC ini, seperti Ollama, LM Studio, atau Jan. Fitur ini nonaktif secara default. Buka **Pengaturan > Berfungsi dengan**, aktifkan **Pakai aplikasi yang sudah ada**, lalu pilih **Cari lagi** untuk melihat aplikasi mana saja yang sedang berjalan. Pilih **Tambah** di samping aplikasi yang Anda inginkan, atau **Tambah secara manual** untuk mengetik alamat seperti 127.0.0.1:8080. Aplikasi-aplikasi ini bekerja melalui alamat yang mereka publikasikan di PC ini, dan hanya alamat di PC ini yang diterima. Jika sebuah aplikasi meminta API key, tempelkan sekali saja: key itu tetap tersimpan di PC ini, terlindungi untuk akun Windows Anda, dan tidak akan pernah ditampilkan lagi. Setiap aplikasi menunjukkan apakah aplikasi itu sedang berjalan dan berapa banyak model yang dimiliki, dan kemampuan setiap model ditampilkan dalam bentuk kata-kata; kalau aplikasi tidak menyebutkannya, tertulis “Tidak dilaporkan oleh aplikasi ini”, dan Anda bisa mencentang kemampuan itu sendiri jika Anda tahu model tersebut memilikinya. Setelah itu, buka **Perangkat dan aplikasi** dan aktifkan **Gunakan model dari aplikasi yang Anda jalankan, seperti Ollama** untuk setiap aplikasi yang Anda izinkan; secara default, opsi ini nonaktif. **Hapus** hanya menghapus koneksi, dan tidak ada yang dihapus dari aplikasi lain. Aplikasi ini tidak berafiliasi dengan aplikasi-aplikasi tersebut; nama mereka dipakai hanya untuk menyebutkan aplikasi mana yang bisa digunakan.

### Editor dan aplikasi chat (MCP), hanya untuk build pribadi

Build pribadi menyertakan program kecil, `portal-ai-host-mcp.exe`, yang memungkinkan editor dan aplikasi chat yang mendukung MCP memakai model di PC ini. Buka **Pengaturan > Akses alat**. Di kartu **Editor dan aplikasi chat (MCP)**, pilih **Buat token untuk MCP** (opsi ini mencentang chat dan embeddings, dan Anda bisa memeriksanya sebelum token dibuat), lalu pilih **Salin konfigurasi** dan tempel teksnya ke pengaturan MCP di aplikasi Anda. Letakkan token Anda di bagian teks yang berbunyi “tempel token alat Anda di sini”: teks yang disalin tidak pernah berisi token. Kartu itu menunjukkan lokasi programnya; kalau program itu tidak berada di samping aplikasi, program tersebut ikut disertakan dalam build pribadi. Program ini hanya mengakses PC ini, dan **Cabut** di bawah Akses alat langsung menghentikannya.

---

## 6. Coba

**Coba** (Ctrl+4) memeriksa apakah model berfungsi. Ketik pertanyaan singkat lalu tekan **Tanya** (atau Ctrl+Enter). **Hentikan**
mengakhiri jawaban, **Hapus** mengosongkan halaman. Beberapa pertanyaan saran juga disediakan. Tampilan ini menunjukkan berapa lama kata
pertama muncul dan kecepatannya dalam token per detik. Apa pun yang kamu ketik di sini tidak disimpan.

[screenshot: Coba dengan sebuah jawaban dan baris keterangan waktu]

---

## 7. Pengaturan performa

**Pengaturan > Performa** mencegah AI memperlambat PC Anda. Perubahan langsung berlaku; model yang sudah tidak muat akan
dimuat ulang dengan batas yang baru atau dibongkar (file-nya tetap ada di disk). **Setel ulang ke default** mengembalikan
bagian ini ke semula.

| Pengaturan | Fungsinya | Default |
|---|---|---|
| Performa | Preset: **Senyap** (kecepatan sekitar setengahnya, PC tetap responsif), **Seimbang** (kecepatan bagus, program Anda lebih dulu), **Cepat** (balasan tercepat, program lain bisa melambat), **Kustom** | Seimbang |
| Memori maksimum untuk AI | AI tidak pernah memakai memori lebih dari ini | 80% dari memori PC |
| Selalu sisakan | Memori yang disisakan untuk program lain Anda | Ditentukan oleh preset |
| Jalankan di | **Otomatis** (kartu grafis saat membantu), **Kartu grafis** (tercepat, jika modelnya muat), **Prosesor** (lebih lambat, kartu grafis bebas untuk game) | Otomatis |
| Memori grafis untuk AI | Batas memori grafis yang boleh dipakai AI | Ditentukan oleh preset |
| Inti prosesor | Inti yang lebih sedikit membuat PC tetap responsif | Ditentukan oleh preset |
| Prioritas | **Rendah** (pekerjaan Anda lebih dulu) atau **Normal** | Rendah |
| Penggunaan prosesor maksimum | Batas atas penggunaan prosesor | Tanpa batas (100%) |
| Kurangi beban saat | AI berjalan dengan prioritas paling rendah dan memakai paling banyak setengah prosesor Anda, lalu kembali normal saat kondisi itu berakhir. Pilih salah satu: ada game atau program layar penuh yang berjalan, PC memakai baterai, aplikasi Portal sedang sibuk dengan pekerjaan langsung seperti dikte | Program layar penuh, baterai, dan aplikasi sibuk aktif |

**Penjadwalan batch latar belakang** (di topik Kecepatan dan memori) mengatur pekerjaan latar belakang yang mengantre:
jeda saat PC memakai baterai, jeda saat game atau pekerjaan grafis berat berjalan, dan bila perlu jalankan hanya tengah
malam antara jam yang Anda pilih. Obrolan interaktif, dikte, dan aplikasi yang sedang Anda pakai tidak pernah menunggu
pekerjaan ini. Pekerjaan gambar dan video yang sedang berjalan saat Host dimulai ulang akan berlanjut setelahnya.

Di bawah **Bebaskan memori saat diam** pada **Pengaturan > Umum**, Anda bisa memilih **Tetap muat model**, **Setelah 5
menit**, atau **Setelah 10 menit** (default 10 menit, 5 menit saat memakai baterai). Model akan dimuat lagi saat aplikasi
berikutnya memintanya. Menahannya tetap termuat membuat balasan lebih cepat, tapi memori terpakai terus-menerus.

Petunjuk pada slider memberi tahu apakah memori yang dipilih cukup untuk memuat model sepenuhnya di kartu grafis, sebagian
di prosesor, atau hanya di prosesor, dan menawarkan model yang lebih kecil jika model saat ini sudah tidak muat.

[screenshot: Pengaturan > Performa]

**Pemecahan masalah:** jawaban yang lambat di PC dengan kartu grafis biasanya berarti modelnya hanya muat sebagian di kartu grafis. Pilih model yang
lebih kecil, atau naikkan Memori grafis untuk AI. Jika PC kamu tersendat-sendat saat dipakai, pilih Senyap atau turunkan Penggunaan prosesor maksimum.

---

## 8. Notifikasi

**Pengaturan > Notifikasi** mengatur pesan singkat Windows yang muncul saat ada sesuatu yang butuh perhatianmu dan jendelanya tertutup. Notifikasi akan diam saat ada program layar penuh di depan, dan belum pernah berulang lebih dari sekali dalam beberapa menit.

| Sakelar | Arti |
|---|---|
| Unduhan model selesai atau gagal | Aktif secara default |
| Aplikasi meminta persetujuan | Aktif secara default |
| Mesin AI berhenti atau pemeriksaan gagal | Aktif secara default |
| Perangkat memasangkan atau terhubung dari luar | Aktif secara default (peringatan pada [bagian 10](#10-perangkat-di-pc-ini)) |

Kamu bisa mematikan salah satunya secara terpisah. **Setel ulang ke default** di halaman yang sama akan mengembalikannya.

---

## 9. Mengizinkan perangkat lain menggunakan PC ini

**Pengaturan > Perangkat lain.** Secara default nonaktif. Saat aktif, laptop milikmu sendiri atau PC lain di jaringan
rumahmu bisa meminta menggunakan AI PC ini. Sebuah perangkat harus dipasangkan dengan kode terlebih dahulu, dan setiap
aplikasi di dalamnya tetap butuh persetujuanmu.

### Pasangkan perangkat

1. Aktifkan **Izinkan perangkat lain menggunakan AI PC ini**. Windows mungkin meminta izin untuk sebuah aturan jaringan.
2. Tekan **Pasangkan perangkat**. Kode dan kode QR muncul, dan **Salin tautan** menyalin tautan pairing.
3. Di perangkat lain, buka aplikasi Portal-nya (atau Portal AI Host dalam mode klien, [bagian 12](#12-menggunakan-pc-rumah-anda-dari-laptop-mode-klien)), pilih untuk terhubung ke sebuah PC, lalu pindai kodenya, ketikkan kodenya, atau tempel tautannya.
4. Perangkat itu memastikan bahwa ia benar-benar berbicara dengan PC ini sebelum mengirim apa pun, lalu menampilkan nama PC dan sidik jari untuk mengonfirmasi.

Kode itu hanya berlaku sekali, selama 5 menit, untuk satu perangkat. Percobaan yang salah menghanguskan kode tersebut;
buat kode baru dengan **Pasangkan perangkat**. **Batalkan pairing** menghentikannya.

[screenshot: kode pairing dan kode QR]

### Perangkat yang dipasangkan

Setiap perangkat yang dipasangkan terdaftar lengkap dengan waktu terakhir digunakan dan tombol **Hapus**. Menghapus
sebuah perangkat langsung menghentikan aksesnya, dan permintaan yang sedang berjalan ikut berakhir. Perangkat itu harus
memasangkan ulang untuk bisa kembali. Paling banyak **16** perangkat bisa dipasangkan.

### Pengaturan lain di kartu ini

- **Juga akses PC ini dari luar rumah** (relay), lihat [bagian 13](#13-dari-luar-rumah-relay-dan-kunci-akses-relay). Default: aktif setelah perangkat lain diaktifkan.
- **Kunci akses relay**, lihat bagian 13. Default: nonaktif.
- **Perangkat boleh mengganti model**, lihat [bagian 11](#11-kontrol-model-dan-dua-model-sekaligus). Default: nonaktif.

**Yang melintasi jaringan:** permintaan dan jawaban berjalan terenkripsi di antara perangkat milikmu sendiri. Koneksi
jaringan rumah menggunakan sertifikat yang di-pin oleh perangkat saat memasangkan. Tidak ada yang dikirim ke server kami,
kecuali — secara opsional — relay buta (bagian 13).

**Pemecahan masalah:** *Perangkat tidak bisa menemukan PC ini:* periksa bahwa keduanya berada di jaringan yang sama, PC
ini dalam keadaan bangun, dan host berjalan. *Kodenya "salah" atau "habis":* buat kode baru. *"Tidak ada di jaringan
rumahmu":* pasangkan sekali di rumah terlebih dahulu.

---

## 10. Perangkat di PC ini

Halaman **Perangkat PC ini** menampilkan satu kartu untuk setiap laptop yang dipasangkan. Di sinilah kamu bisa melihat apa
yang sedang dilakukan setiap laptop dan membatasinya.

[screenshot: Perangkat di PC ini dengan dua kartu perangkat]

### Yang ditampilkan pada kartu

- Status (Daring, Diam, Luring), rute (Jaringan rumah atau Relay (di luar)), dan terakhir terlihat.
- Apa yang sedang dijalankannya sekarang, dan apa yang sedang menunggu.
- Permintaan dan token hari ini, dengan grafik batang 7 hari, per aplikasi.
- Model yang sedang dipakai, siapa yang memuatnya, serta kecepatan dalam token per detik dan waktu hingga byte pertama.

### Kontrol

| Kontrol | Fungsinya |
|---|---|
| Jeda / Lanjutkan | Menjeda seluruh perangkat, atau salah satu aplikasinya. Laptop mendapat jawaban "dijeda" yang jelas dan memakai cadangannya sendiri, jika kamu sudah mengaturnya. |
| Ganti nama | Mengubah nama yang ditampilkan untuk perangkat |
| Batas | Prioritas, batas harian, jam tenang, dan model yang diizinkan (di bawah) |
| Kontrol model (sakelar) | Memungkinkan perangkat ini memuat dan membongkar model. Lihat [bagian 11](#11-kontrol-model-dan-dua-model-sekaligus) |
| Ambil kembali | Membongkar model yang dimuat oleh perangkat ini. Pilihan asli PC ini kembali berlaku. Tidak ada file model yang disentuh. |
| Lupakan | Menghapus perangkat. Aksesnya langsung berhenti dan riwayat penggunaannya dihapus. Model tidak disentuh. |

**Batas** (di bawah tombol **Batas** pada kartu, lalu **Simpan**):

- **Prioritas sama dengan aplikasi PC ini.** Nonaktif (default): aplikasi milik PC ini diproses lebih dulu. Aktif: perangkat
  mengantre dalam barisan yang sama.
- **Permintaan per hari** dan **Token per hari.** Default: tanpa batas. Jika sudah habis, perangkat diberi tahu untuk kembali
  setelah tengah malam pada PC ini.
- **Jam tenang**, dengan **Dari** dan **Sampai** (waktu PC ini). Perangkat tidak mendapat jawaban pada rentang waktu itu.
  Default: nonaktif.
- **Model yang boleh digunakan perangkat ini.** Default: semua model.

### Mode gaming

Di bagian atas halaman. **Default: nonaktif.** Jika aktif, panggilan dari perangkat lain diberi tahu bahwa PC ini sedang
sibuk saat kamu bermain, sehingga game tetap mendapat kartu grafis. PC ini dihitung "gaming" ketika Windows melaporkan
sebuah game layar penuh, atau ketika program lain membuat mesin 3D kartu grafis sibuk di angka 40% atau lebih selama
sekitar 10 detik, jadi game dalam jendela atau jendela tanpa bingkai juga ikut dihitung. Perhitungan berhenti sekitar
30 detik setelah bebannya berakhir. Jika penghitung grafis tidak tersedia di PC kamu, hanya pemeriksaan layar penuh yang
dipakai. Laptop lalu kembali ke mode cadangan sesuai pengaturan di laptop itu sendiri.

### Peringatan

Notifikasi Windows muncul saat perangkat baru dipasangkan, dan saat sebuah perangkat terhubung melalui relay dari luar.
Matikan lewat **Pengaturan > Notifikasi > Perangkat memasangkan atau terhubung dari luar**.

### Data

Angka pemakaian hanya berupa hitungan (jumlah permintaan dan token per aplikasi per hari, disimpan selama 7 hari). Tidak ada teks prompt maupun jawaban yang disimpan.
**Lupakan** hanya menghapus file pemakaian perangkat tersebut dan tidak menyentuh apa pun yang lain.

## 11. Kontrol model dan dua model sekaligus

Secara default, laptop yang dipasangkan memakai model apa pun yang dimuat oleh PC ini. Anda bisa memberi perangkat lebih banyak.

### Kontrol model

**Pengaturan > Perangkat lain**, pada baris perangkat: **Kontrol model** (default: Nonaktif). Jika diaktifkan, laptop bisa:
- memuat dan melepas model yang terpasang di PC ini,
- memilih tempat model berjalan (Otomatis, Kartu grafis, Memori sistem, atau Hanya prosesor),
- memilih model mana dari model di PC ini yang dipakai masing-masing aplikasi di laptopnya.

Perangkat itu tidak pernah bisa mengunduh, menghapus, memeriksa, atau mengimpor model, mengubah pengaturan, atau menyentuh file Anda, baik dengan izin maupun tanpa izin.
Matikan opsi ini, dan panggilan berikutnya dari perangkat akan ditolak. Menghapus perangkat akan mencabut izin tersebut, dan memasangkan kembali tidak
mengembalikannya.

PC ini menunjukkan siapa memuat apa: "Dimuat oleh <device>: <model> (kartu grafis)". **Ambil kembali** (di kartu dan di Pengaturan)
melepas model yang dimuat oleh perangkat. Pilihan asli PC ini kembali dan dimuat pada permintaan berikutnya.

### Dua model sekaligus

Dengan Kontrol model, laptop boleh memertahankan model kedua yang dimuat di PC ini, misalnya satu di kartu grafis dan satu di
memori sistem.
- Model Anda tetap di slot pertama. Model perangkat masuk ke slot kedua, jadi perangkat tidak pernah menyingkirkan model Anda
  hanya untuk mendapatkan modelnya sendiri.
- Setiap slot punya antreannya sendiri, jadi dua model bisa menjawab pada saat yang sama. Permintaan yang menyebut model kedua
  akan diteruskan ke sana; selain itu semuanya ke model Anda.
- Sebelum memuat, host menghitung pemakaian slot yang lain terhadap batas Anda. Model kedua yang tidak muat akan ditolak
  ("memori tidak cukup"). Tidak ada yang dihentikan secara diam-diam.
- Pilihan Anda selalu menang. Jika Anda memilih model lain, melepas salah satu model, atau model Anda sendiri butuh memorinya,
  model milik perangkat akan dihentikan dan perangkat diberi tahu.
- Model kedua milik perangkat tidak dipertahankan selamanya; model itu dilepas seperti biasa saat tidak aktif.
- **Hanya prosesor** menjalankan model tanpa lapisan grafis, memakai sekitar setengah prosesor, misalnya model pembantu di
  prosesor sementara model lain memakai kartu grafis.

[screenshot: Halaman Model dengan dua model yang dimuat oleh pemilik berbeda]

### Perangkat boleh mengganti model

**Pengaturan > Perangkat lain > Perangkat boleh mengganti model** (default: Nonaktif). Nonaktif: perangkat tidak bisa melepas model yang sedang
dipakai aplikasi Anda sendiri. Aktif: perangkat bisa, dan aplikasi Anda akan memuat kembali modelnya pada permintaan berikutnya. Jika ada dua perangkat, perangkat yang pertama memuat
akan mempertahankan modelnya.

---

## 12. Menggunakan PC rumah Anda dari laptop (mode klien)

Mode klien membuat Portal AI Host di laptop memakai AI dari PC Anda yang lain, bukan menjalankan model sendiri. Aplikasi di
laptop tetap berfungsi seperti biasa.

### Menyiapkan

1. Di PC rumah, aktifkan **Izinkan perangkat lain menggunakan AI PC ini** lalu tekan **Pasangkan perangkat** ([bagian 9](#9-mengizinkan-perangkat-lain-menggunakan-pc-ini)). Tekan **Salin tautan** dan kirim tautan itu ke laptop.
2. Di laptop, buka **Pengaturan > PC rumah** (atau pilih **Gunakan PC rumah saya** di jendela selamat datang).
3. Di **Tempat AI berjalan**, pilih **Gunakan PC rumah saya**. Jendela **Gunakan PC rumah saya** terbuka. Tempel tautannya dengan **Tempel tautan**, tekan **Berikutnya**, periksa nama dan sidik jari PC, lalu **Pasangkan**. Beri nama laptop tersebut.
4. Beranda kini menampilkan nama PC beserta statusnya: **Terhubung - jaringan rumah**, **Terhubung - lewat relay**, **Menghubungkan...**, atau **Tidak dapat dijangkau**.

[screenshot: jendela pemasangan pada laptop]

### Pengaturan (Pengaturan > PC rumah)

| Pengaturan | Pilihan | Default |
|---|---|---|
| Tempat AI berjalan | PC ini / Gunakan PC rumah saya | PC ini |
| Jika PC rumah tidak dapat dijangkau | **Tidak ada** (aplikasi memakai AI bawaannya sendiri) / **Gunakan model laptop ini** (dimuat saat dibutuhkan) | Tidak ada |
| Koneksi di luar rumah | **Otomatis** / **Manual** (lalu sakelar **Gunakan relay** hanya berlaku untuk sesi ini dan kembali ke semula saat aplikasi ditutup) | Otomatis |

- Pertama kali PC rumah tidak dapat dijangkau, Anda akan ditanya sekali tentang apa yang harus dilakukan; Anda bisa mengubahnya di sini kapan saja.
- **Pasangkan PC** memasangkan kembali; **Batalkan pemasangan** melupakan PC tersebut (model dan unduhan tetap seperti semula); **Ganti PC** (di Beranda) membuka pengaturan ini; **Jalankan AI di sini** (di Beranda) keluar dari mode klien dan tetap menyimpan pemasangan tersebut.
- Jika Kontrol model diberikan oleh PC rumah, **Model di <nama PC>** muncul lengkap dengan tombol Muat, Bongkar, dan penempatan, serta **Model PC untuk setiap aplikasi**. Tanpa itu, halaman tersebut menampilkan "Minta pemilik <nama PC> mengaktifkan Kontrol model untuk laptop ini".
- Laptop dalam mode klien tidak menerima koneksi dari perangkat lain dan tidak bisa menjadi jalur perantara ke PC rumah Anda.

### Apa yang terjadi pada model milik laptop ini

Saat masuk ke mode klien, model yang sedang dimuat di laptop dibongkar untuk membebaskan memori. Berkas model, unduhan, dan folder model
tidak tersentuh. Saat keluar, model dimuat kembali saat diminta.

### Pemecahan masalah

- **Tidak dapat dijangkau:** periksa apakah PC di rumah menyala dan berada di jaringan yang sama, atau aktifkan relay.
- **"Laptop ini dihapus dari PC":** PC di rumah yang menghapusnya. Pilih **Pasangkan lagi**.
- **"Identitas <PC> berubah":** sertifikat PC tidak lagi cocok dengan yang tersimpan di laptop. Jika Anda tidak
  mengharapkan ini, jangan pasangkan lagi. Jika tidak, batalkan pemasangan, lalu pasangkan lagi.
- **Gagal pasangkan dari luar rumah:** pasangkan sekali di rumah dulu; tautan pemasangan harus mengarah ke alamat di jaringan rumah Anda.
- **Dijeda, jam tenang, ada game yang berjalan, atau batas harian sudah habis:** PC memberi tahu laptop alasannya; laptop memakai cadangannya sendiri.

**Tempat penyimpanan:** laptop menyimpan data pemasangannya di folder data host, di bawah `client\`. Kunci perangkat dan token
dilindungi untuk pengguna Windows Anda. **Batalkan pemasangan** akan menghapusnya. Backup folder ini tidak bisa dipulihkan di pengguna Windows lain.

---

## 13. Dari luar rumah: relay dan kunci akses relay

Relay memungkinkan perangkat yang dipasangkan mengakses PC Anda dari mana saja. **Pengaturan > Perangkat lain > Juga akses PC ini dari
luar rumah.**

- PC Anda terhubung ke layanan relay kecil. Relay hanya meneruskan byte yang sudah diacak dan tidak bisa dibaca, dan tidak
  menyimpan konten apa pun. Setiap perangkat tetap harus dipasangkan dan menandatangani setiap permintaan.
- Baris status menampilkan **Dapat diakses dari luar rumah**, **Hanya jaringan rumah**, **Menghubungkan ke relay...** atau
  **Tidak dapat mengakses relay**.
- Ini berjalan lewat port web biasa, jadi sebagian besar jaringan kantor mengizinkannya.
- **Perangkat kantor:** konten pekerjaan akan masuk ke PC pribadi Anda. Periksa aturan kantor Anda dulu.

### Kunci akses relay

**Pengaturan > Perangkat lain > Kunci akses relay** (default: nonaktif). Saat aktif, hanya perangkat yang dipasangkan dengan
kunci di kode pemasangan yang bisa mengakses PC ini melalui relay, sehingga orang asing tidak bisa menghabiskan slot relay
untuk PC Anda.

- Aktifkan **sebelum pemasangan**. Perangkat yang sudah dipasangkan sebelumnya harus dipasangkan ulang agar bisa memakai
  relay (jaringan rumah tetap berfungsi).
- **Kunci baru** membuat kunci baru setelah konfirmasi. Setiap perangkat yang dipasangkan harus dipasangkan ulang untuk
  memakai relay; di rumah tidak ada yang berubah. Menghapus perangkat tidak mengubah kunci, jadi gunakan **Kunci baru**
  setelah menghapus perangkat yang tidak Anda percayai.
- Jika file kunci tidak bisa digunakan, relay tetap nonaktif dan bukan terbuka, dan jaringan rumah tetap berfungsi. File
  kunci yang rusak disimpan terpisah dengan nama `.bad` dan tidak pernah ditimpa.
- Jika sakelarnya tidak mau tetap aktif, layanan relay mungkin perlu diperbarui di sisi mereka. Matikan lagi sakelarnya.

**Batas:** relay membatasi seberapa cepat dan seberapa banyak sebuah perangkat bisa mengirim, jadi satu perangkat tidak bisa
membanjiri layanan. Penggunaan normal jauh di bawah batas ini.

---

## 14. Privasi dan laporan crash

- **Tidak ada analitik atau pelacakan penggunaan.** Hanya laporan crash yang bisa keluar dari PC Anda, dan itu pun hanya jika Anda membiarkannya aktif.
- **Teks Anda tetap di perangkat Anda.** Prompt dan jawaban tidak pernah disimpan atau dicatat oleh host. Log hanya berisi jumlah,
  waktu, dan status.
- **Laporan crash aktif secara default dan bisa Anda matikan.** Jika jendela atau host di latar belakang mengalami crash, laporan singkat
  membantu kami memperbaikinya. Matikan kapan saja di **Pengaturan > Privasi > Kirim laporan crash**; perubahannya langsung berlaku.
  Jendela selamat datang juga punya pilihan yang sama, sudah tercentang secara default, sebelum apa pun dikirim.
  - **Yang dikirim:** jenis error dan lokasi kejadiannya (nama fungsi dan modul), versi aplikasi dan Windows, apakah itu
    build dari Store, serta apakah laporan berasal dari jendela atau dari host.
  - **Belum pernah dikirim:** prompt atau jawaban, apa pun yang Anda ketik, nama file atau path folder, nama komputer atau
    nama pengguna Anda, aplikasi mana yang memakai host, atau alamat IP Anda. Teks error dibuang.
  - **Disimpan selama 90 hari**, lalu dihapus.
  - **Yang dikirim** (Pengaturan > Privasi) membuka halaman privasi.
- **Semuanya dienkripsi** saat meninggalkan PC ini menuju perangkat Anda yang lain.
- **Kebijakan privasi:** Tentang > **Kebijakan privasi**.
- Ada pertanyaan atau ingin meminta laporan dihapus? mindthaapp@gmail.com.

[screenshot: Pengaturan > Privasi dengan sakelar laporan crash]

---

## 15. Tempat data Anda disimpan, pencadangan, dan penghapusan

Semuanya berada di dalam folder data milik aplikasi sendiri. **Tentang > Buka folder data** membukanya.

| Isi | Lokasi (di dalam folder data) | Perlu dicadangkan? |
|---|---|---|
| Model yang sudah diunduh | `models\`, atau `Portal AI Host Models\` di dalam folder yang Anda pilih di Pengaturan | Opsional. Model ini bisa diunduh lagi. Ukurannya besar. |
| Pengaturan | `settings.json` | Ya |
| Aplikasi yang diizinkan dan token-nya | Penyimpanan aplikasi host | Tidak bisa dipindahkan (dilindungi untuk pengguna Windows Anda) |
| Perangkat yang dipasangkan, batas, dan statistik penggunaan | Penyimpanan perangkat host dan satu berkas statistik kecil per perangkat | Tidak bisa dipindahkan |
| Pemasangan laptop (mode klien) | `client\` | Tidak bisa dipindahkan. Pasangkan lagi di PC baru. |
| Log | `logs\` (berputar, dibatasi 10 MB) | Tidak |
| Berkas discovery untuk aplikasi | `discovery\host.json` | Tidak |

**Mencadangkan:** tutup Portal AI Host, lalu salin folder data. Pengaturan dan model bisa dipulihkan dengan menyalinnya kembali. Izin
aplikasi, pemasangan perangkat, dan token dilindungi untuk pengguna Windows dan PC Anda, jadi di PC baru Anda perlu mengizinkan
aplikasi dan memasangkan perangkat lagi.

**Menghapus:**
- *Satu model:* **Model > Hapus**. Hanya berkas yang diunduh host yang dihapus.
- *Sisa berkas:* **Model > Bebaskan ruang**.
- *Satu perangkat:* **Lupakan** (Perangkat di PC ini) atau **Hapus** (Pengaturan).
- *Akses sebuah aplikasi:* **Cabut akses** (Perangkat dan aplikasi).
- *Semuanya:* copot pemasangan aplikasi. Folder model khusus yang Anda pilih akan tetap ada; hapus folder `Portal AI Host Models`
  di dalamnya sendiri kalau Anda ingin benar-benar membersihkannya.

Aplikasi ini tidak pernah menghapus apa pun yang tidak dibuatnya sendiri dan tidak pernah menimpa berkas Anda. Model yang Anda
tambahkan sendiri hanya dihapus sebagai salinan milik host (berkas asli Anda tetap utuh).

---

## HomeLab: apakah layanan rumah saya aktif?

Tab HomeLab adalah papan status hanya-baca untuk server dan perangkat yang Anda jalankan di rumah, seperti media server atau NAS. Tab ini hanya memeriksa apakah masing-masing perangkat menjawab. Tab ini tidak pernah memulai, menghentikan, atau mengubah apa pun di perangkat tersebut.

- **Tambah layanan** meminta nama, grup (opsional), jenis pemeriksaan, dan alamat. Pemeriksaan halaman web memerlukan alamat http:// atau https://. Pemeriksaan port memerlukan nomor port. Pemeriksaan ping akan beralih ke port jika ping diblokir.
- Setiap kartu menampilkan titik dan satu kata (Aktif, Lambat, Tidak menjawab, Dijeda, Belum diperiksa). Arahkan kursor ke kartu untuk melihat waktu jawabnya dan kapan terakhir kali aktif. Tekan Enter pada kartu untuk mengeditnya, Delete untuk menghapusnya (Anda akan dimintai konfirmasi lebih dulu), lalu Alt+Up dan Alt+Down untuk memindahkannya.
- Layanan diperiksa sekitar sekali per menit, beberapa sekaligus, dengan batas waktu 5 detik. Sebuah layanan menjadi "Tidak menjawab" setelah dua pemeriksaan gagal berturut-turut. Anda hanya menerima satu notifikasi untuk setiap gangguan, dan pemeriksaan dijeda saat ada game atau aplikasi layar penuh yang berjalan.
- Secara default, hanya alamat yang ada di jaringan rumah Anda yang diterima. Untuk alamat publik, centang "Alamat ini berada di luar rumah saya".
- Daftar ini disimpan dalam homelab.json di folder data host. File itu tidak pernah menyimpan kata sandi atau token; file yang menyimpannya tidak akan dibaca, dan tab ini memberi tahu Anda soal itu.

## 16. Pintasan keyboard

| Tombol | Aksi |
|---|---|
| Ctrl+1 | Beranda |
| Ctrl+2 | Model |
| Ctrl+3 | Perangkat dan aplikasi |
| Ctrl+4 | Perangkat PC ini |
| Ctrl+5 | Coba |
| Ctrl+, | Pengaturan |
| F1 | Tentang |
| Ctrl+Enter | Tanya, di Coba |
| Esc | Tutup Yang baru atau dialog |

Daftar ini juga ada di menu aplikasi > **Pintasan keyboard**.

Tampilan: **Pengaturan > Tampilan** menyediakan Tema (bawaan: pengaturan Windows Anda), Material jendela (Mica), Sudut
(Bulat), Kerapatan (Standar), Ukuran teks (Normal), dan Gerakan (Ikuti Windows). Mode kontras tinggi Windows selalu memakai
warna sistem yang solid.

---

## 17. Pemecahan masalah dan FAQ

**Host bilang tidak berjalan.** Tekan **Mulai Portal AI Host** di Beranda. Kalau tidak bisa mulai, restart PC; kalau
masih gagal, instal ulang dari Store.

**"Pengguna Windows lain di PC ini sudah menjalankan Portal AI Host."** Minta pengguna itu menutupnya, atau masuk sebagai
dia.

**Jawaban lambat.** Lihat bagian 7. Model yang terlalu besar untuk memori kartu grafis Anda akan berjalan sebagian di
prosesor.

**Sebuah aplikasi bilang AI tidak tersedia.** Pastikan aplikasi itu diizinkan (Perangkat dan aplikasi), tidak dijeda, dan
ada model yang terpasang serta tidak terlalu besar untuk PC.

**Jawaban pertama lambat, yang berikutnya cepat.** Modelnya sedang beristirahat. Dia dimuat pada permintaan pertama.
Pilih **Simpan model tetap dimuat** di Pengaturan > Umum untuk menghindari ini.

**Apakah data saya dikirim ke suatu tempat?** Tidak. Prompt dan jawaban tetap di perangkat Anda. Hanya laporan crash yang
bisa keluar (bagian 14), dan Anda bisa mematikannya.

**Bisakah saya memakainya tanpa internet?** Bisa, setelah satu model diunduh.

**Apakah ini berbayar?** Tidak.

**Model mana yang harus saya pilih?** Yang direkomendasikan. Pilih yang lebih kecil kalau PC Anda terasa lambat, atau yang
lebih besar kalau Anda ingin jawaban lebih baik dan punya memorinya.

**Unduhannya macet di "Memeriksa unduhan"?** Tunggu dulu. File besar butuh waktu sebentar untuk diperiksa.

**Pairing bilang "terlalu banyak perangkat".** Batasnya 16 perangkat. Hapus salah satunya.

**Di mana ikon tray?** Klik tanda panah di dekat jam untuk menampilkan ikon tersembunyi.

Kalau masih buntu, buka **Tentang > Salin versi**, lalu tulis ke mindthaapp@gmail.com dan tempel versinya di pesan Anda.

---

## 18. Akan datang nanti

Fitur-fitur ini masih direncanakan dan belum ada di aplikasi saat ini.

- **Kategori model di halaman Model:** dikelompokkan berdasarkan tugas (chat dan menulis, koding, penalaran, visi, embeddings, suara)
  lengkap dengan filter dan pencarian.
- **Memilih model mana yang menjawab**, serta model yang saling meminta bantuan, di AI Portal.
- **Versi macOS.**

---

## 19. Dukungan

- **Masukan dan ide:** Tentang > **Kirim masukan atau usulkan ide**.
- **Pertanyaan dukungan dan privasi:** mindthaapp@gmail.com.
- **Versi:** Tentang menampilkannya, dan **Salin versi** menyalinnya ke clipboard untuk kamu sertakan dalam pesan.
- **Lisensi:** Portal AI Host menyertakan llama.cpp (lisensi MIT), yang menjalankan model di PC-mu. Model-model tersebut diunduh
  di bawah lisensinya masing-masing (Apache 2.0 atau MIT). Lihat Tentang.
