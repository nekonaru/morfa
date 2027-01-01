# Changelog

Apa yang berubah di setiap versi Morfa. Versi terbaru di paling atas.

## v2.4.1

Rilis poles kecil untuk layar Beranda: baris statistik dan filter lebih lega, dan judul Konversi terbaru tidak lagi terdesak.

## Peningkatan

- **Statistik Beranda yang terbaca.** Setiap angka tetap berkelompok dengan labelnya dan angka dibuat semi-tebal, sehingga baris dashboard membungkus per pasangan utuh, bukan kata yang menempel.
- **Filter lebih lega.** Empat filter riwayat kini memakai grid 2x2 dengan kolom penuh, sehingga placeholder-nya tidak pernah terpotong.

## Perbaikan bug

- **Judul Konversi terbaru tetap utuh.** Bersihkan, Ekspor JSON dan Ekspor CSV pindah ke barisnya sendiri, bukan memotong judul di kolom samping yang sempit.

## v2.4.0

Tampilan baru: irisan donut kaca dan transparan dengan kilauan aksen lembut, palet terang/gelap yang lebih jelas, target sentuh lebih besar, dan spring yang lebih halus di seluruh aplikasi.

## Fitur baru

- **Donut kaca.** Irisan transparan sehingga desktop terlihat di baliknya, dengan kilauan aksen lembut di balik irisan yang disentuh.

## Peningkatan

- **Palet yang lebih jelas.** Terang menggunakan halaman off-white dan teks arang; gelap menggunakan halaman biru laut dalam dan aksen yang lebih cerah.
- **Target lebih besar.** Radius sudut dan target sentuh diperbesar untuk sentuhan yang lebih mudah.
- **Gerak yang lebih halus.** Spring buka/tutup donut dan penekanan irisan terasa lebih cepat.
- **Gerak kartu konsisten.** Kartu dan panel mengangkat sedikit saat hover, dengan border bernuansa aksen dan bayangan lebih dalam, di seluruh aplikasi.

## v2.3.0

Penyempurnaan gerak dan umpan balik: antarmuka hanya menggerakkan yang bisa dikompos, pengguna keyboard melihat satu cincin fokus yang jelas, dan konversi yang selesai mendapat nada pelan serta semburan kecil.

## Fitur baru

- **Suara saat konversi selesai.** Nada pendek dan pelan (pasangan naik bila semua berhasil, turun bila ada yang gagal), dibuat aplikasi sendiri tanpa berkas suara, diputar dengan pemutar platform. Watch folder tetap hening. Bisa dimatikan di Pengaturan → Umum.

## Peningkatan

- **Satu cincin fokus di mana-mana.** Fokus keyboard menggambar cincin 2 px berwarna aksen di sekeliling kontrol; setting aksesibilitas yang ada menentukan apakah cincin tampil.
- **Hasil diumumkan.** Judul kartu progres menjadi live region sopan untuk pembaca layar, mengikuti setting aksesibilitas.
- **Target ikon lebih besar.** Setiap tombol ikon minimal 24 × 24 piksel (WCAG 2.5.8).
- **Kartu toast muncul dengan fade di kompositor**: animasi masuk tidak lagi menganimasikan properti layout, jadi tumpukan kartu tidak memicu pass layout.
- **Semburan konfeti saat job berakhir baik**, digambar dengan primitif Avalonia, berhenti saat selesai, dan hilang sepenuhnya pada reduced motion.

## Perbaikan bug

- **PIN pairing Connect bertahan melewati satu rotasi.** PIN tetap berlaku selama jendela 30 detik berikutnya, jadi PIN yang dibaca tepat sebelum berganti tidak gagal saat diketik di ponsel.

## v2.2.1

Perbaikan keamanan dan stabilitas untuk Connect, serta perbaikan pratinjau Develop.

## Perbaikan bug

- **Connect aman saat banyak permintaan bersamaan.** Sesi dipakai bersama oleh thread request tanpa lock: lockout PIN bisa dilewati dengan tebakan paralel, kode pairing sekali pakai bisa dipakai dua kali, dan daftar perangkat bisa gagal saat diubah.
- **Upload dan kuota Connect terjaga.** Upload yang gagal tidak lagi meninggalkan berkas separuh, kuota 2 GB menghitung isi folder bersama yang sudah ada (juga antar restart), dan upload sampai 500 MB berfungsi: batas bawaan Kestrel 30 MB diam-diam menolaknya.
- **WebSocket halaman ponsel memeriksa asalnya**, seperti permintaan lain.
- **Develop melaporkan gambar yang tidak terbaca** alih-alih gagal di latar belakang.

## v2.2.0

Update format besar: puluhan format dan reader baru, kotak alat PDF lengkap, tool Sign, Develop, Clean dan Connect, serta envelope yang mengonversi berkas di dalam berkas bertanda tangan atau cadangan.

## Fitur baru

- **Kotak alat PDF.** Rentang halaman menerima `odd`, `even`, dan `reverse`; Split bisa membuat satu berkas tiap N halaman, sejumlah bagian sama besar, atau satu berkas per rentang; PDF gabungan bisa punya halaman kosong antar berkas; beberapa halaman bisa muat di satu lembar; anotasi dan formulir bisa diratakan; PDF bisa dibuat grayscale; `--pages` mengatur halamannya di baris perintah.
- **Slide yang bisa diedit.** PDF ke PPTX menaruh teks setiap halaman di kotak teks editable di atas gambar halaman, bukan hanya gambar per slide.
- **Tandatangani PDF.** Tanda tangan diketik, digambar, atau berupa gambar foto, diletakkan di halaman PDF dan disimpan sebagai salinan.
- **Develop.** Gambar atau RAW kamera dengan slider eksposur, white balance, tone, warna, dan ketajaman, pratinjau langsung, lalu simpan.
- **Clean.** Menemukan alamat email, nomor telepon, dan nomor kartu di halaman dengan OCR lalu menutupinya hitam pada salinan.
- **Connect.** Ponsel menjangkau komputer lewat Wi-Fi lokal dengan PIN atau tautan sekali pakai, mengirim catatan dan berkas, dan menerima notifikasi; ponsel yang terpasang bisa diputus kapan saja. Tidak ada yang ke Internet.
- **Envelope.** `.p7m` bertanda tangan dan `.bak` generik (atau `.wbk` Word) dikonversi sebagai berkas di dalamnya, jadi P7M ke PDF ke JPG satu konversi.
- **Banyak format baru, dibaca**: Krita, tile elevasi SRTM, CALS, kursor animasi, tekstur Valve VTF dan Blizzard BLP, dokumen Paint.NET, property list XML dan biner, alignment FASTA / PHYLIP / NEXUS, struktur MDL MOL, Obsidian Canvas, XMind, draw.io, Final Cut FCPXML, lirik KuGou KRC, subtitle Blu-ray SUP (dengan OCR), Studiomdl SMD, Autodesk 3DS, OpenStreetMap, Garmin FIT, rute RTZ, GeoPackage, kamus Sogou, jamovi OMV, workbook XLSB, XPS dan OpenXPS, arsip VPK / GMA / BSP, image BIN/CUE, DAV, FLIC, Bink, HLS, modul tracker, dan MIDI.
- **Banyak format baru, ditulis**: palet GIMP dan Adobe, MIDI ke partitur MusicXML, ringtone M4R iPhone, XML Final Cut Pro 7, SMD dan 3DS lewat engine model, alias paket ZIP (paket Minecraft, NuGet, paket Android dan Windows).

## Peningkatan

- **Decoder DXT bersama** untuk reader tekstur, dan satu penulis SVG bordir untuk DST, JEF, dan PES.
- **Skema settings 49**: Sign PDF bergabung ke tool PDF.
- **Password PDF dilindungi DPAPI di Windows** (dari v2.1.1).

## Perbaikan bug

- **Re-plan shaping hanya lewat envelope** bila ada, sehingga berkas yang butuh shaping aksara kompleks tetap mengambil rute LibreOffice.
- **Halaman engine dan ekspektasi donut** diperbarui untuk setiap reader baru.

## v2.1.1

Proteksi kata sandi dan actions diperbarui: password PDF tersimpan dilindungi DPAPI di Windows, dan action cache CI naik ke v6.1.0.

## Peningkatan

- **Password PDF terlindungi saat tersimpan di Windows.** Preset menyimpan password yang dilindungi DPAPI (`passwordProtected`) bukan teks biasa, termasuk di file antrian persisten. Build lama mengabaikan field baru ini dengan aman.
- **Action cache CI diperbarui.** Langkah `actions/cache` berpindah dari commit v5 yang dipin ke v6.1.0, tetap dipin dengan SHA penuh.

## v2.1.0

Command line menjadi lengkap: statistik, manifest batch, dan completion shell bergabung ke CLI, serta switch dan progress bar mengumumkan tujuannya.

## Fitur baru

- **Statistik CLI.** `morfa stats` (dengan `--json`) melaporkan konversi, tingkat sukses, byte, format dan preset teratas dari riwayat yang sama dengan dashboard Home.
- **Manifest batch.** `morfa batch jobs.json` menjalankan setiap job dalam manifest format 1 secara berurutan, mendukung `--dry-run` dan `--json`, serta tetap berjalan setelah job gagal.
- **Completion shell.** `morfa completions powershell|bash|zsh` mencetak script completion untuk perintah ini.

## Peningkatan

- **Switch dan progress bar aksesibel.** Switch pengaturan, toggle watch folder, dan progress bar kini membawa nama screen reader.
- **Dependabot lebih tenang.** Usulan major Magick.NET 15 dan PDFsharp 6.5+ yang diblokir diabaikan dengan alasan tercatat.

## v2.0.2

Penyempurnaan kedua: update major library yang tertunda masuk bila aman, dan tombol ikon kini mengumumkan namanya.

## Peningkatan

- **SkiaSharp 4 dan Svg.Skia 5.2.5.** Kode gambar dimigrasi ke `SKPathBuilder` dan `SKFont`; build tetap nol warning.
- **Engine lebih baru.** PDFtoImage 6, Unhwp 0.25, dan Microsoft.Extensions 11 diadopsi. Magick.NET tetap 14 karena 15 menghapus library native Intel macOS; PDFsharp tetap 6.2.4 karena 6.5 memerlukan license key akun.
- **Tombol ikon aksesibel.** Tombol close, dismiss, move, dan remove berbentuk ikon di notifikasi, toast, dan editor kini punya nama screen reader.
- **Tes lebih stabil.** Tes FBX byte-fuzz tidak lagi menuntut batas wall-clock di bawah beban paralel.

## Perbaikan bug

- **Memperbaiki kebocoran native builder** saat mengoutline teks shaped untuk output SVG.

## v2.0.1

Penyempurnaan: library diperbarui dalam versi major yang sama, setiap action CI dipin ke commit, dan `main` dilindungi.

## Peningkatan

- **Library diperbarui.** Avalonia 12.2.1 dan library konverter (ACadSharp, AngleSharp, Markdig, PDFsharp tetap 6.2.4 dengan sengaja) diperbarui dalam versi major masing-masing.
- **Supply chain dipin.** Setiap langkah GitHub Actions kini memakai SHA commit penuh, bukan tag major mengambang.
- **Branch protection aktif.** `main` memerlukan pull request serta check `build` dan `changes`, dengan riwayat linear.

## v2.0.0

Update besar v2: konversi bertahan setelah restart, donut bisa dipakai dengan keyboard, workflow bisa disimpan dan dijalankan ulang, riwayat bisa dicari, dan watch folder mengatur file berdasarkan aturan.

## Fitur baru

- **Antrian konversi persisten.** Job disimpan ke `.queue-v2.json` dan dilanjutkan setelah restart. `morfa queue list`, `pause`, `resume`, dan `clear` mengaturnya.
- **Donut keyboard dan pencarian.** Panah berpindah antar slice, Enter memilih, Tab membalik, dan mengetik menyaring slice. Preset yang sering dipakai naik ke depan.
- **Workflow tersimpan.** File resep versi 2 menyimpan langkah berulang. `morfa run recipe.json FILES...` menjalankannya dengan file antara di folder sementara dan output akhir yang stabil.
- **Dashboard riwayat.** Home mencari berdasarkan teks, format, status, preset, dan watch folder. Entri bisa disematkan, diberi tag, dan dicatat.
- **Ekspor riwayat JSON.** Home mengekspor seluruh riwayat ke JSON selain CSV.
- **Watch folder bersyarat.** Aturan mengarahkan file berdasarkan nama, format, dan ukuran, menghapus output lama, serta mengingat file yang terlalu sering gagal agar tidak dicoba ulang setelah restart.
- **Manajer engine.** `morfa engines list|verify|pin|offline|online` memeriksa engine opsional, memverifikasi checksum, menyimpan pin saran, dan memblokir unduhan.
- **Bundel konfigurasi.** `morfa config export|import` memindahkan settings, preset, dan profil dalam satu file JSON tanpa kata sandi atau isi file.
- **Dry run dan event CLI.** `morfa convert --dry-run` menampilkan rute dan output tanpa menulis, sedangkan `--json-events` menghasilkan progres yang bisa dibaca mesin.
- **Doctor CLI.** `morfa doctor` memeriksa settings, engine, disk, dan izin platform, dengan `--fix` untuk perbaikan aman.

## Peningkatan

- **Schema settings 47 dan 48.** Opsi queue, workflow, rule, aksesibilitas, diagnostik, dan engine mendapat bagian sendiri, dengan cadangan sebelum migrasi.
- **Tulisan antrian lintas proses.** Mutex bernama mencegah app dan CLI menimpa update antrian satu sama lain.
- **Thumbnail terbaru.** Hanya seperlima cache tertua yang dibuang, sehingga cache penuh tidak memuat ulang seluruh daftar.
- **Donut multi-monitor.** Jendela radial tetap berada di area kerja layar yang memuat kursor.
- **Dok dwibahasa.** README dan catatan rilis tetap sinkron dalam Inggris dan Bahasa Indonesia.

## Perbaikan bug

- **Keluar tidak lagi meninggalkan konversi.** Job yang berjalan dibatalkan dan diselesaikan sebelum layanan dibongkar.
- **Job gabungan melaporkan kegagalan.** Merge yang gagal menandai file-file sebagai gagal, bukan menghitungnya sebagai sukses.
- **Output XML menyaring karakter terlarang.** Link XHTML hanya menjaga skema aman, SVG melepas memori Skia, dan jalur media Pandoc hanya ditulis ulang di target gambar.
- **Thunar dan installer lebih aman.** uca.xml yang rusak tidak menggagalkan entri file manager lain, dan installer Linux tidak mengganti `~/.local/bin/morfa` milik program lain.
- **Tulisan settings lebih aman.** Reader memakai share-delete, rename dicoba ulang, dan file sementara tersisa dibersihkan saat startup.
- **Retensi watch folder tepat sasaran.** Hanya output yang tercatat untuk aturan yang dihapus, dan retensi berjalan walau tidak ada file baru.
- **Mode offline memblokir unduhan engine.** Sakelar offline memblokir installer, termasuk paket bahasa OCR.

## v1.3.0

Penyegaran stabilitas: keluar dari aplikasi membatalkan konversi yang sedang berjalan, job merge melaporkan kegagalan dengan benar, watch folder mencoba masalah sementara, dan ekspor CSV baru ada di Home.

## Fitur baru

- **Ekspor riwayat ke CSV.** Tombol baru di Home menulis konversi terakhir (tanggal, preset, state, sumber, output, kegagalan) ke file CSV UTF-8.

## Perbaikan bug

- **Keluar dari aplikasi kini membatalkan konversi yang berjalan.** Dulu quit meninggalkan job di tengah run, membuat file setengah jadi di path yang terlihat oleh user.
- **Job merge tidak lagi melaporkan nol kegagalan.** Merge yang mengonversi setiap part tetapi gagal menggabungkannya sekarang menggagalkan file-file itu, sehingga batch bisa dicoba lagi dan watch folder tidak menghitungnya sebagai sukses.
- **Batch watch folder yang gagal di-requeue dengan stabilitas baru.** Sampai tiga percobaan per sesi sebelum dihitung gagal.
- **Migrasi settings tidak lagi dilewatkan ketika profiles.json hilang.** Migrasi bisa hilang diam-diam walau schema masih di-bump.
- **Warna danger brush mode gelap mudah dibaca.** Teks putih di merah muda pucat tidak terbaca; danger kini merah solid.
- **Tombol CTA utama muncul kembali.** Class `accent` yang dipakai Install, Launch, retry dan aksi sejenisnya tidak punya style; sekarang tampil sebagai tombol accent berisi.
- **Mengaktifkan context menu dengan uca.xml rusak gagal dengan rapi.** Hanya export Thunar yang gagal, bukan seluruh SetContextMenu.
- **Mematikan context menu tetap berjalan melewati uca.xml rusak.** Entri file manager lain tetap dihapus.
- **Installer Linux tidak lagi mengganti `~/.local/bin/morfa` milik program lain.** Hanya refresh symlink buatan Morfa; sisanya dibiarkan dan dilaporkan.
- **Uninstaller Linux dan macOS tetap berjalan walau Morfa tidak bisa cleanup registrasi.** Sisanya tetap dihapus.
- **Resolusi nama output berhenti setelah 1000 kandidat bernomor.** Folder sumber pathological tidak bisa memutar loop ini selamanya.
- **Tulisan settings memakai share-delete, mencoba ulang rename, dan membersihkan file `.tmp` tersisa saat startup.**
- **Shortcut tanpa password tidak dimunculkan paksa oleh migrasi.** Migrasi pengaturan yang menambahkan kembali trigger kosong dihapus.
- **Entri trigger memperlakukan `.exe` case-insensitively.** `.exe` di bagian mana pun nama sebelumnya dipotong; sekarang hanya di bagian akhir.
- **Jalur media Markdown yang ditulis ulang oleh round-trip Pandoc diganti hanya di target gambar.** String biasa yang kebetulan cocok dengan jalur di dokumen tidak tersentuh.
- **Konversi SVG melepas native Skia picture saat selesai.**
- **Output XHTML hanya menjaga skema link yang dikenal (http/https/mailto/ftp/ftps/tel).** Skema lain tetap teks, bukan menjadi link yang bisa diklik.
- **Output XML menyaring karakter yang dilarang XML 1.0.** Escape unicode rusak di sebuah sel tidak lagi merusak file.
- **FFmpeg concat list memakai forward slash.** Path Windows tidak lagi perlu di-escape ganda.
- **Status watch folder kini berjalan di UI thread.** Sebelumnya state yang dibind ke DataContext mungkin diperbarui dari background thread.

## Peningkatan

- **Thumbnail konversi terakhir menghapus lima persen terlama, bukan menghapus semua.** Cache penuh tidak lagi memuat ulang seluruhnya dari disk; entri yang panas tetap ada.
- **Concurrency planner diurutkan dalam waktu linear; sanitizer memakai satu set karakter frozen yang dipakai ulang.** Alokasi di setiap jalur konversi turun.
- **Schema settings hanya naik, tidak pernah turun.** File settings yang ditulis build lebih baru tetap menyimpan penanda schema-nya saat downgrade.

## v1.2.2

Penyegaran stabilitas: antrian tidak lagi mati di tengah batch, watch folder menghormati pembatalan dan mencoba batch yang gagal, serta beberapa bug konverter yang bisa merusak file diperbaiki.

## Perbaikan bug

- **Konversi tidak lagi berhenti setelah satu file gagal.** Handler job-finished yang menulis history bisa throw dan mematikan worker antrian, membuat semua file berikutnya macet. Handler sekarang dipisahkan.
- **Watch folder berhenti dengan bersih.** Token stop tidak diteruskan ke job konversi, sehingga batch yang berjalan menghalangi shutdown selamanya dan perubahan aturan bisa membuat watcher dobel. Konversi sekarang menghormati token, penerapan aturan diserialisasi, dan race apply yang membocorkan watcher hilang.
- **Watch folder mencoba batch yang gagal.** Batch yang konversinya tidak bisa dimulai (preset dihapus, engine tidak ada) dibuang selamanya. Sekarang di-requeue dengan batas tiga percobaan per file per sesi.
- **File DICOM tidak lagi overflow pixel count.** Baris dikali kolom wrap integer 32-bit untuk gambar besar, membuat guard pixel data tidak berguna dan alokasi bisa gagal diam-diam.
- **Buku KF8 (Kindle) tidak lagi menulis mojibake.** Part file membawa UTF-8 BOM di atas byte Latin-1, sehingga teks non-ASCII tidak terbaca. Sekarang didecode dengan code page dari header.
- **Pixel buffer native dari Magick.NET sekarang dimatikan.** Tiga call site menahan memori native lebih lama dari yang dibutuhkan.
- **Daftar shortcut yang dikosongkan tidak lagi dimunculkan paksa.** Migrasi pengaturan menambahkan kembali shortcut bawaan setiap kali daftarnya kosong, jadi menghapus semua shortcut tidak permanen.
- **Settings dan watch state ditulis dengan temp file unik.** Dua proses (aplikasi dan CLI) bisa menulis ke file `.tmp` yang sama dan menerbitkan file campuran.

## Peningkatan

- **Pengurutan katalog bebas alokasi.** Prioritas konverter dihitung sekali dan list terurut dibangun dalam waktu linear.
- **Sanitasi output path memakai satu set karakter frozen,** menghemat alokasi concat pada setiap output path.
- **Jendela Clip cutter menggunakan satu route planner** untuk semua path yang dijatuhkan, bukan membangun satu per path.
- **API obsolete diganti.** `PlaceholderText` menggantikan `Watermark`; `BoundingBox` menggantikan `Bounds` / `GlyphRectangle` yang dihapus; `cref` memenuhi syarat untuk kejelasan.

## v1.2.1

Morfa membawa slide "Yang baru di Morfa 1.2.0", halaman Tentang yang lebih rapi dan chrome yang lebih lembut, serta menghilangkan contoh uji coba.

## Fitur baru

- **Yang baru di Morfa 1.2.0.** Pembaruan kini memutar tiga slide: bar atas dua baris, halaman general yang bergulir, dan panel yang turun ke bawah konten saat jendela sempit.

## Peningkatan

- **Chrome yang lebih lembut.** Jendela, setiap halaman, dan Setup di-restyle: warna halaman dan permukaan yang lebih hangat, huruf lebih kecil, sudut lebih bulat, bayangan lebih ringan.
- **Contoh uji coba hilang.** Kartu "Konversi contoh" tidak lagi tampil di Home; Morfa membuka area lepas yang bersih.

## Perbaikan bug

- **Pemberitahuan pihak ketiga di Tentang bisa dibaca.** Panelnya membuka selebar kartu penuh: judulnya tidak terpotong dan tabel lisensi tidak lagi wrap satu karakter per baris.

## v1.2.0

Seluruh jendela utama Morfa dan setiap halamannya menjalani desain ulang: navigasi dua tingkat di bar atas, tata letak yang berbeda untuk setiap halaman, dan panel yang menumpuk di bawah konten utama ketika jendela sempit.

## Peningkatan

- **Bar atas dua tingkat.** Sidebar hilang: baris pertama memuat logo, empat grup serta tombol unduhan, GitHub, Sponsor dan versi; baris kedua menampilkan halaman-halaman grup yang dipilih dan mengingat halaman terakhir yang dipakai.
- **Tata letak yang khas per halaman.** Home dibuka dengan drop zone yang lebih besar dan kolom konversi terbaru; editor donut dibangun dengan baris pill profil dan tray palet penuh; preset menjadi galeri kartu di sebelah editor; shortcut dibuka dengan strip status hook dan dua panel bawah; folder pantau menjadi aliran panel; Mesin beralih antara paket opsional dan urutan prioritas; Tema mendapat pratinjau langsung yang tetap terlihat saat kamu menggulir; Umum mendaftar bagian-bagiannya dalam daftar isi; Tentang dibuka dengan hero dan tiga panel berdampingan.
- **Panel menumpuk saat jendela sempit.** Pada lebar minimum, panel samping turun ke bawah konten utama alih-alih menciut atau bergulir ke samping.

## Perbaikan bug

- **Halaman toolbar donut dibuka dari bagian atas.** Tab palet tidak lagi menggulir halaman ke bawah ke tab yang dipilih.


## v1.1.0

Pengguna baru bisa mencoba Morfa dengan contoh bawaan, melewati langkah engine tanpa ribet, dan memindahkan preset mereka antar PC.

## Fitur baru

- **Jalankan pertama dengan sesuatu untuk dicoba.** Sebuah gambar contoh bawaan menunggu di Home: satu klik mengonversinya ke JPEG, sehingga konversi pertama tidak butuh file sendiri.
- **Engine dengan caramu.** Langkah engine kini mengutamakan melewatkannya; kebanyakan format sudah bekerja, dan engine tetap opsional sampai sebuah format benar-benar membutuhkannya.
- **Beberapa cara mensponsori.** Jendela Sponsor kembali dengan lima opsi: GitHub Sponsors, Saweria, SociaBuzz, Bagibagi, dan Buy Me a Coffee.
- **Impor preset yang lebih aman.** Bundle preset simpanan berformat lebih baru kini ditolak dengan pesan yang jelas.

## v1.0.0

Morfa kini tampil dan berperilaku seperti produknya sendiri, bukan seperti leluhur Filee-nya.

## Peningkatan

- **Identitas sendiri, di mana-mana.** Logo, ikon jendela, Setup, dan warna aksen berpindah dari donut dan ungu warisan ke tanda morfa berwarna teal.
- **Sponsor langsung ke GitHub.** Tombol Sponsor sekarang membuka GitHub Sponsors secara langsung, tanpa jendela berisi layanan lain.

## v0.1.1

Logo, ikon jendela, Setup, dan warna aksen kini memakai identitas produk ini sendiri.

## Peningkatan

- **Identitas sendiri, di mana-mana.** Logo, ikon jendela, Setup, dan warna aksen berpindah dari donut dan ungu warisan ke tanda morfa berwarna teal.
- **Sponsor langsung ke GitHub.** Tombol Sponsor sekarang membuka GitHub Sponsors secara langsung, tanpa jendela berisi layanan lain.

## v0.1.0

Rilis mandiri pertama Morfa: konverter file drag-and-drop, digarap ulang dari source Filee.

## Fitur baru

- **Donut di kursor.** Tahan sebuah tombol, tarik file kamu dan jatuhkan ke sebuah format; hanya format yang cocok untuk file itu yang muncul.
- **263 format, tanpa software lain.** Gambar, PDF, Word, Excel, PowerPoint, HWP, e-book, arsip, font, CAD, model 3D dan data geospasial berjalan tanpa Office, Hancom Office atau LibreOffice.
- **Langsung dari browser.** Tarik gambar, tautan ke file atau unduhan dari Chrome, Edge, Firefox atau Safari dengan cara yang sama.
- **Crop sebelum mengonversi.** Slice Crop membuka gambar satu per satu, dan hanya bagian yang dipilih yang disimpan.
- **Potong klip.** Potong klip dari video dengan timeline, musik, fade dan penghapusan bagian sepi.
- **Watch folder.** Konversi setiap file yang masuk ke folder yang kamu pilih.
- **Dua sisi di setiap donut.** Tekan Tab atau putar roda mouse saat donut terbuka untuk menjangkau format dan alat yang lebih jarang.
- **UI English dan Indonesia.** Default English; ganti ke Bahasa Indonesia di Settings.

## Peningkatan

- **Terinspirasi Filee.** Morfa adalah reimplementasi yang terinspirasi dari [Filee](https://github.com/KnifeLemon/Filee), digarap ulang menjadi proyeknya sendiri dengan namespace, struktur dan identitasnya sendiri. Katalog engine converter, pipeline dan desain toolbar donut berasal dari source Filee yang berlisensi MIT.
- **Konversi paralel.** Banyak file dikonversi sekaligus, dan rute multi-langkah (HWP ke HWPX ke DOCX) ditemukan otomatis.
- **Konversi terbaru.** Setiap hasil muncul di Home dengan thumbnail.

