# Portal AI Host: hướng dẫn sử dụng

Portal AI Host chạy một mô hình AI trên PC của bạn và chia sẻ nó với các ứng dụng Portal của bạn. Những câu hỏi và tệp
của bạn vẫn nằm trên chính máy của bạn. Hướng dẫn này giải thích từng phần của ứng dụng, các thiết lập hoạt động ra sao, và bạn nên làm gì khi có sự cố.

Những chỗ cần chèn hình ảnh được đánh dấu `[screenshot: ...]`.

## Những gì phiên bản Store bao gồm

- Tải xuống và chạy các mô hình trò chuyện và văn bản trên PC của bạn, với ngân sách bộ nhớ và vị trí lưu trữ (card đồ họa, bộ nhớ hoặc bộ xử lý).
- Chia sẻ chúng với các ứng dụng Portal trên PC này, kèm lời nhắc quyền cho từng ứng dụng.
- Một tab HomeLab kiểm tra xem các máy chủ và thiết bị trong nhà của bạn có phản hồi hay không, và một trang Ứng dụng dành cho các ứng dụng đi kèm của Portal.
- Ghép nối các thiết bị khác trong mạng gia đình và dùng các mô hình của PC này từ máy tính xách tay.
- Trang Thiết bị: tạm dừng một thiết bị, giới hạn hằng ngày, giờ yên lặng, mỗi thiết bị được dùng những mô hình nào, chế độ chơi game.
- Hai mô hình cùng lúc cho một thiết bị đáng tin cậy.
- Thông báo, báo cáo sự cố (bật theo mặc định, có thể tắt) và dữ liệu của bạn được lưu ngay trên máy của bạn.

- Tạo ảnh và video, xuất MP4 và ghép các đoạn clip, cùng tính năng tăng nét video, trên PC Intel và AMD (x64).
- Giọng nói: chuyển giọng nói thành văn bản, trả lời bằng giọng nói, và một giọng nói mới tạo từ đoạn ghi âm ngắn, chỉ khi người nói đã đồng ý.
  Giọng nói cần PC Intel hoặc AMD (x64).
- Khóa truy cập relay (mục 13), khi dịch vụ relay đã được cập nhật.

**Chưa có trên PC Arm:** tạo ảnh và video, công cụ video và giọng nói. Trò chuyện và chia sẻ mô hình vẫn hoạt động như trên mọi PC.
Âm thanh trong video MP4 dùng bộ mã hóa âm thanh đi kèm Windows; nếu PC của bạn không có bộ này, hãy thêm Windows Media
Feature Pack trong Cài đặt > Hệ thống > Tính năng tùy chọn.

**Tìm kiếm thư viện ảnh theo ý nghĩa:** các ứng dụng dùng Host có thể yêu cầu Host mô tả hình ảnh và từ ngữ trong cùng một không gian chung, nhờ đó thư viện ảnh có thể được tìm kiếm theo những gì có trong ảnh, bằng nhiều ngôn ngữ. Việc này chỉ diễn ra trên PC này và cần PC Intel hoặc AMD (x64).

## Mục lục

1. [Bắt đầu nhanh](#1-bắt-đầu-nhanh)
2. [Yêu cầu hệ thống, cài đặt, cập nhật, gỡ cài đặt](#2-yêu-cầu-hệ-thống-cài-đặt-cập-nhật-gỡ-cài-đặt)
3. [Làm quen với giao diện](#3-làm-quen-với-giao-diện)
4. [Mô hình](#4-mô-hình)
5. [Ứng dụng và quyền](#5-ứng-dụng-và-quyền)
6. [Dùng thử](#6-dùng-thử)
7. [Cài đặt Hiệu năng](#7-cài-đặt-hiệu-năng)
8. [Thông báo](#8-thông-báo)
9. [Để thiết bị khác dùng PC này](#9-để-thiết-bị-khác-dùng-pc-này)
10. [Thiết bị trên PC này](#10-thiết-bị-trên-pc-này)
11. [Điều khiển mô hình và Hai mô hình cùng lúc](#11-điều-khiển-mô-hình-và-hai-mô-hình-cùng-lúc)
12. [Dùng PC ở nhà từ laptop (chế độ client)](#12-dùng-pc-ở-nhà-từ-laptop-chế-độ-client)
13. [Ở ngoài nhà: relay và khóa truy cập relay](#13-ở-ngoài-nhà-relay-và-khóa-truy-cập-relay)
14. [Quyền riêng tư và báo cáo lỗi](#14-quyền-riêng-tư-và-báo-cáo-lỗi)
15. [Dữ liệu của bạn được lưu ở đâu, sao lưu và xóa](#15-dữ-liệu-của-bạn-được-lưu-ở-đâu-sao-lưu-và-xóa)
16. [Phím tắt](#16-phím-tắt)
17. [Khắc phục sự cố và câu hỏi thường gặp](#17-khắc-phục-sự-cố-và-câu-hỏi-thường-gặp)
18. [Sẽ có sau](#18-sẽ-có-sau)
19. [Hỗ trợ](#19-hỗ-trợ)

---

## 1. Bắt đầu nhanh

1. Cài Portal AI Host từ Microsoft Store rồi mở lên.
2. Cửa sổ chào mừng sẽ kiểm tra PC của bạn (bộ nhớ, card đồ họa, dung lượng đĩa trống) và đề xuất một model. Chọn
   **Bắt đầu với cài đặt được đề xuất**, hoặc **Tải xuống** để tự chọn model. **Chọn sau** sẽ bỏ qua bước này.
3. Tìm biểu tượng khay hệ thống gần đồng hồ. Portal AI Host nằm im ở đó chờ bạn. Nhấp vào đó để xem nhanh trạng thái.
4. Mở **Dùng thử** và hỏi một câu ngắn để kiểm tra xem model có chạy được không.
5. Lần đầu tiên một app Portal muốn dùng AI, một hộp thoại sẽ hỏi bạn cho phép hay từ chối.

[screenshot: cửa sổ chào mừng với model được đề xuất]

Nếu bạn dùng laptop và muốn dùng AI từ PC ở nhà thay vì trên máy, hãy chọn **Dùng PC ở nhà của tôi** trong cửa sổ chào mừng. Xem
[mục 12](#12-dùng-pc-ở-nhà-từ-laptop-chế-độ-client).

**Miễn phí hay trả phí:** Portal AI Host miễn phí. Bạn không cần tài khoản, đăng nhập hay mua gì để dùng bất kỳ tính năng nào trong hướng dẫn này.

---

## 2. Yêu cầu hệ thống, cài đặt, cập nhật, gỡ cài đặt

### Yêu cầu

| | Tối thiểu | Được khuyến nghị |
|---|---|---|
| Windows | Windows 11 (21H2, build 22000) trở lên, x64 hoặc Arm64 | Tương tự |
| Bộ nhớ | 8 GB | 16 GB trở lên (32 GB trở lên nếu dùng mô hình lớn) |
| Đồ họa | Không (khi đó mô hình chạy trên bộ xử lý, chậm hơn) | Card đồ họa Vulkan có 8 GB bộ nhớ video trở lên (AMD, NVIDIA hoặc Intel) |
| Dung lượng đĩa trống | 5 GB | 25 GB |

Mỗi mô hình nặng từ 2 đến 20 GB. Máy Arm64 chạy mô hình trên bộ xử lý. Bạn chỉ cần kết nối internet để tải
mô hình và cho tính năng relay; khi mô hình đã nằm trên máy, bạn dùng ngoại tuyến được.

### Cài đặt

Cài từ Microsoft Store. Không cần gì khác: không Python, không dòng lệnh, không phần mềm nào khác. Bộ engine AI
nằm ngay trong ứng dụng.

### Khởi động cùng Windows

**Cài đặt > Chung > Khởi động cùng Windows** (mặc định: tắt, trừ cửa sổ chào mừng với "Start with recommended
settings" sẽ bật nó lên). Khi bật, Portal AI Host sẽ chạy chờ trong khay hệ thống sau khi bạn đăng nhập, để các ứng dụng
dùng được ngay.
- Nếu công tắc báo rằng nó chỉ có trong ứng dụng đã cài, bạn đang chạy một bản phát triển.
- Nếu bạn đã tắt nó trong Task Manager (Ứng dụng khởi động), hãy bật lại ở đó.
- Nếu tổ chức của bạn đặt cấu hình này, công tắc sẽ bị khóa.

### Cập nhật

Microsoft Store sẽ cập nhật ứng dụng. Sau khi cập nhật, **Có gì mới** sẽ mở một lần. Bạn có thể mở lại từ menu của ứng dụng.
Các mô hình vẫn ở nguyên chỗ cũ qua các lần cập nhật.

### Gỡ cài đặt

Gỡ ứng dụng trong **Cài đặt Windows > Ứng dụng**. Các mô hình trong thư mục mặc định được lưu trong dữ liệu riêng của
ứng dụng và sẽ bị xóa cùng ứng dụng. Thư mục mô hình tùy chỉnh mà bạn tự chọn thì không bị đụng tới. Hãy xem
[mục 15](#15-dữ-liệu-của-bạn-được-lưu-ở-đâu-sao-lưu-và-xóa) trước khi gỡ nếu bạn muốn giữ lại điều gì.

---

## 3. Làm quen với giao diện

Bên trái liệt kê các trang sau. Khi cửa sổ hẹp, danh sách này sẽ thu gọn vào sau nút menu.

| Trang | Dùng để làm gì | Phím tắt |
|---|---|---|
| Trang chủ | Trạng thái, mô hình đang hoạt động, mức dùng bộ nhớ, ứng dụng nào đang dùng AI ngay lúc này | Ctrl+1 |
| Mô hình | Tải xuống, sử dụng và xóa mô hình. Có hai tab: **Mô hình** và **Tải xuống** | Ctrl+2 |
| Thiết bị và ứng dụng | Cho phép hoặc xóa các ứng dụng Portal, tạm dừng chúng, đặt mức ưu tiên | Ctrl+3 |
| Thiết bị của PC này | Các máy tính xách tay và điện thoại đã ghép nối với PC này (xem [mục 10](#10-thiết-bị-trên-pc-này)) | Ctrl+4 |
| Dùng thử | Hỏi mô hình một câu ngắn | Ctrl+5 |
| HomeLab | Các máy chủ ở nhà của tôi có đang chạy không? (xem [HomeLab](#homelab-các-dịch-vụ-ở-nhà-tôi-có-đang-chạy-không)) | |
| Ứng dụng | Tìm và mở các ứng dụng Portal đi kèm hoạt động cùng Host | |
| Cài đặt | Tất cả những thứ có thể tùy chỉnh | Ctrl+, |
| Giới thiệu | Phiên bản, giấy phép và phản hồi | F1 |

Menu của ứng dụng chứa Cài đặt, Phím tắt, Có gì mới và Giới thiệu.

**Tab Tải xuống.** Các mô hình bạn đang tải, cùng những lượt tải đã xong hoặc bị lỗi, nằm ở tab **Tải xuống** của
trang Mô hình, để Trang chủ luôn tập trung vào những thứ đang chạy. Một chấm nhỏ trên tab cho biết khi có việc đang
được thực hiện.

**Trang Ứng dụng.** Liệt kê các ứng dụng Portal đi kèm đã cài trên PC này, kèm nút mở từng ứng dụng, và gợi ý những
ứng dụng bạn chưa có. **Làm mới** sẽ kiểm tra lại, còn **Khôi phục gợi ý đã ẩn** sẽ đưa về các gợi ý mà bạn
đã tắt.

**Cài đặt** mở ra một trang chủ với các thẻ trạng thái trực tiếp và một ô tìm kiếm, rồi một danh sách ngắn các chủ đề: AI trên PC này,
Tốc độ và bộ nhớ, Mô hình và lưu trữ, Thiết bị khác, Giao diện và cảm giác, Quyền riêng tư, Hoạt động với và Truy cập công cụ. Các tùy chọn
ít dùng hơn nằm trong **Tinh chỉnh**, và mỗi chủ đề đều có nút **Khôi phục mặc định**. Những tên cũ được dùng trong hướng dẫn này tương ứng
với các chủ đề sau: Hiệu năng nằm trong Tốc độ và bộ nhớ, Giao diện nằm trong Giao diện và cảm giác, còn Chung, Thông báo
và cài đặt Hệ thống thì tìm được qua ô tìm kiếm.

**Thanh Cập nhật.** Ở bản Store, một thanh ở trên cùng sẽ báo khi Microsoft Store có phiên bản mới hơn, kèm nút mở
trang Store. Nhấn Đóng để ẩn thanh này đi. Ứng dụng không tự tải xuống hay cài đặt gì cả.

**Trang chủ** cho biết AI đang Sẵn sàng, Đang trả lời, Đang chuẩn bị mô hình, Đang nghỉ (mô hình sẽ thức dậy khi một ứng dụng yêu cầu), hay chưa có mô hình nào. **NGAY BÂY GIỜ** cho biết ứng dụng nào đang nhận được câu trả lời và tốc độ vào khoảng bao nhiêu từ mỗi giây. Ở đó cũng hiện mô hình dùng bao nhiêu bộ nhớ và bộ nhớ đồ họa, cùng nút **Tải ngay** / **Gỡ ngay**. **HÔM NAY** đếm số yêu cầu của từng ứng dụng. Một thẻ sức khỏe sẽ báo "Mọi thứ đều ổn" hoặc liệt kê những gì cần để ý, mỗi mục kèm một cách sửa chỉ với một cú nhấp, chẳng hạn như Tải mô hình, Khởi động lại bộ máy, Kiểm tra tệp hoặc Mở cài đặt hiệu năng.

[screenshot: Trang chủ khi một ứng dụng đang dùng mô hình]

Biểu tượng khay hệ thống mở một hộp thoại nhỏ: mô hình, bộ nhớ, yêu cầu gần nhất và hàng đợi, cùng **Mở ứng dụng** và **Gỡ mô hình**.

[screenshot: hộp thoại bật lên từ khay hệ thống]

Nếu chương trình host chưa chạy, Trang chủ sẽ có **Khởi động Portal AI Host**. Nếu nó tự đóng nhiều hơn một lần, thanh **Chế độ an toàn** sẽ cho biết nó đã khởi động với các thiết lập thận trọng. Các ứng dụng của bạn vẫn dùng bình thường; bạn hãy khởi động lại máy tính nếu tình trạng này cứ lặp lại.

---

## 4. Mô hình

Mô hình chính là AI làm việc giúp bạn. **Mô hình** (Ctrl+2) liệt kê những gì bạn đang có và những gì bạn có thể thêm.

### Mô hình được đề xuất

Ở lần chạy đầu tiên và trên trang chủ, ứng dụng sẽ đề xuất "mô hình tốt nhất cho PC này" kèm một lý do dễ hiểu, dựa trên bộ nhớ RAM, bộ nhớ đồ họa và dung lượng đĩa trống của bạn. Khi có mô hình tốt hơn, một thanh thông báo sẽ hiện **Có mô hình tốt hơn**. Mô hình bạn đang dùng vẫn được giữ cho đến khi mô hình mới sẵn sàng, và bạn tự chọn thời điểm xóa mô hình cũ.

### Tải một mô hình

1. Mở **Mô hình**. Chọn một mô hình trong mục **Mô hình bạn có thể thêm**.
2. Nhấn **Tải xuống**. Một thanh sẽ hiện tiến trình và thời gian còn lại.
3. Bạn có thể **Tạm dừng** và **Tiếp tục** bất cứ lúc nào. **Dừng** sẽ bỏ phần đã tải (sau khi bạn xác nhận).
4. Host kiểm tra các tệp đã tải trước khi dùng chúng.
5. Khi xong, nhấn **Dùng mô hình này**.

Tiến trình của mọi lần tải được hiển thị trên thẻ **Tải xuống** của trang Mô hình. Bạn có thể tải tiếp sau khi khởi động lại và các tệp sẽ được kiểm tra từng tệp một. Việc tải cần đủ dung lượng đĩa trống; nếu không đủ, trang sẽ cho biết còn thiếu bao nhiêu và gợi ý **Đổi thư mục trong Cài đặt**. PC được giữ thức trong lúc đang tải (Cài đặt > Hiệu năng, mặc định bật).

[screenshot: Trang Mô hình với một lần tải đang tiến hành]

Mô hình có ghi "Mô hình này có thể quá lớn cho PC này" vẫn tải được, nhưng có thể chạy chậm hoặc không đủ dung lượng.

### Chi tiết, kiểm tra tệp, tải lại, xóa

- **Chi tiết** cho biết mô hình này phù hợp với việc gì, những điều cần lưu ý, lượng bộ nhớ cần dùng, giấy phép, lần dùng gần nhất và dung lượng mà nó chiếm.
- **Kiểm tra tệp** sẽ kiểm tra lại một mô hình trên đĩa. Thao tác này không bao giờ xóa gì cả. Mô hình bị hỏng sẽ được đánh dấu **Bị hỏng**.
- **Tải lại** (dành cho mô hình bị hỏng) sẽ xóa bản bị hỏng và tải về lại. Không có gì khác bị xóa.
- **Xóa** sẽ gỡ một mô hình khỏi PC này sau khi bạn xác nhận, kèm thông báo cho biết sẽ giải phóng bao nhiêu dung lượng. Nếu mô hình đang được dùng, host sẽ gỡ nó ra trước rồi hỏi bạn sẽ dùng mô hình nào tiếp theo. Chỉ những tệp do host tải về mới bị xóa.

### Thêm mô hình của riêng bạn

**Thêm mô hình** cho phép bạn chọn một tệp `.gguf`. Host sẽ tự tạo một bản sao trong thư mục mô hình. Tệp gốc của bạn không bao giờ bị thay đổi hay di chuyển. Dòng đó được đánh dấu **Do bạn thêm**, và host không thể ước lượng lượng bộ nhớ cần dùng, nên bạn cứ thử rồi xem效果 sao. **Xóa** với kiểu mô hình này chỉ xóa bản sao của host.

### Dùng các mô hình có sẵn trên PC này (nguyên bản, chỉ đọc)

Portal AI Host cũng có thể phát hiện các mô hình `.gguf` mà bạn đã có trong những ứng dụng khác mà không cần sao chép:

- **Tự động kiểm tra khi khởi động:** một lần kiểm tra nhanh chạy nền (tối đa 3 giây) sẽ tìm trong các vị trí đã biết đối với Ollama, LM Studio,
  bộ nhớ đệm Hugging Face, Jan, GPT4All, ComfyUI và bất kỳ thư mục nào bạn đã thêm. Các mô hình tìm được sẽ hiển thị nhãn nguồn (ví dụ
  **Từ Ollama** hoặc **Từ LM Studio**).
- **Tìm kiếm mô hình:** trên trang **Mô hình**, tính năng này quét các ổ đĩa của bạn để tìm tệp `.gguf` và `.safetensors` có dung lượng từ
  100 MB trở lên (tối đa 60 giây, kèm thanh tiến trình và nút **Hủy**). Windows, Program Files, `$Recycle.Bin`, các thư mục hệ thống
  và các tệp thay thế trên đám mây của OneDrive sẽ được bỏ qua.
- **Chọn thư mục** và **Cài đặt > Mô hình > Các thư mục mô hình khác:** chọn một thư mục để theo dõi mô hình, hoặc xem và
  xóa các thư mục đang theo dõi trong Cài đặt.
- **Chỉ đọc và giữ nguyên vị trí:** các tệp được tìm thấy không bao giờ bị sao chép, di chuyển, đổi tên, sửa đổi hay xóa. Các định dạng
  không hỗ trợ (như `.safetensors` hoặc tệp `.gguf` chỉ dành cho diffusion) sẽ hiển thị mờ đi kèm lý do trong chú thích. Nếu một tệp
  biến mất khỏi ổ đĩa, nó sẽ được đánh dấu là **Missing**; chọn **Remove from list** chỉ làm tính năng quên đường dẫn đó.
### LoRA và các preset Nhanh (Lightning)

- **Bộ lọc LoRA:** Trên trang **Mô hình**, chọn chip bộ lọc **LoRA** để xem các adapter LoRA. Các tệp LoRA cục bộ
  (`.safetensors`, `.ckpt`, `.pt`) được tìm thấy trong các thư mục `loras` của bạn (Host `<models>\loras` và ComfyUI `models\loras`) sẽ
  được hiển thị ở chế độ chỉ đọc ngay tại chỗ, không sao chép, di chuyển hay sửa đổi tệp gốc.
- **Khớp mô hình gốc:** Mỗi LoRA đều ghi lại dòng mô hình gốc mà nó hướng tới (ví dụ `SDXL`, `Wan 2.1`, `Wan 2.2`
  hoặc `Qwen-Image`). Các tác vụ tạo ảnh và video hỗ trợ tối đa 8 LoRA với mức strength `0.0`–`2.0` và sẽ chặn kèm thông báo lỗi
  nếu cặp mô hình gốc không khớp, trước khi chạy.
- **Preset Nhanh (Lightning):** Các mô hình ảnh và video được hỗ trợ sẽ hiển thị nút bật/tắt **Nhanh (Lightning)** trên trang **Mô hình**, và
  các tác vụ ảnh/video chấp nhận `speed_preset: "fast_lightning"`. Dùng `speed_preset: "fast_lightning"` sẽ đặt số bước và CFG
  theo các giá trị đã được tài liệu hóa của LoRA (4 bước, CFG 1.0, sampler `euler` cho SDXL, Wan 2.1 và Wan 2.2; cộng thêm Qwen-Image
  trong các bản Personal) và tự gắn LoRA Lightning tương ứng nếu tìm thấy trong các thư mục `loras` của bạn.
- **Giấy phép giữa bản Store và bản Personal:** Các mục trong danh mục và preset phi thương mại hoặc có giấy phép không rõ (như Qwen-Image
  Lightning theo Qwen Research License) chỉ có trong các bản Personal, còn danh mục của bản Store và các preset Lightning sẽ loại bỏ chúng;
  các tệp LoRA tìm thấy cục bộ vẫn hiển thị ở chế độ chỉ đọc.

### Giải phóng dung lượng

**Giải phóng dung lượng** liệt kê những gì còn sót lại mà chính ứng dụng tạo ra: các bản tải chưa hoàn tất mà không có gì đang được tiếp tục, các bản sao cũ còn lại sau khi
chuyển mô hình của bạn, và những mô hình bị phát hiện là hỏng. Bạn xác nhận trước khi bất cứ thứ gì bị xóa. Các mô hình bạn đang dùng và các tệp bạn
tự thêm vào sẽ không bao giờ bị liệt kê. Các bản tải chưa hoàn tất mà bạn vẫn có thể tiếp tục được giữ lại trong một tuần.

### Thư mục mô hình và việc chuyển mô hình của bạn

**Cài đặt > Thư mục mô hình** quy định nơi các bản tải mới sẽ đến. Hãy để trống nếu bạn muốn dùng thư mục mặc định; nhập một đường dẫn đầy đủ chẳng hạn như
`D:\Models` rồi nhấn Enter. Các mô hình đã tải về sẽ không bị chuyển đi hay xóa. Chúng vẫn ở nguyên chỗ và vẫn được liệt kê.
Nếu muốn chuyển chúng, hãy chấp nhận **Chuyển mô hình của tôi đến đó**. Chúng được sao chép, kiểm tra, và chỉ đến lúc đó các bản sao cũ mới bị xóa. Mô hình
đang được dùng sẽ được gỡ đi trong lúc việc này chạy, còn **Hủy chuyển** sẽ giữ mọi thứ nguyên như cũ.

### Ngân sách bộ nhớ và các thanh

Các thanh **Ngân sách bộ nhớ** trên trang Mô hình hiển thị RAM và bộ nhớ card đồ họa: các mô hình đang tải dùng bao nhiêu, lượng được dành riêng trong lúc một
mô hình tải, và lượng còn trống so với giới hạn của bạn (xem
[mục 7](#7-cài-đặt-hiệu-năng)). Nếu một lần tải sẽ vượt quá giới hạn bộ nhớ của bạn, ứng dụng sẽ từ chối kèm lý do rõ ràng trước khi bất cứ thứ gì bị dừng.

[screenshot: các thanh Ngân sách bộ nhớ với hai mô hình đang tải]

### Nơi chạy: card đồ họa, bộ nhớ hay chỉ bộ xử lý

Nơi một mô hình chạy được quyết định bởi **Cài đặt > Hiệu năng > Chạy trên** (Tự động, Card đồ họa, Bộ xử lý). Một mô hình không
vừa card đồ họa sẽ chạy một phần trên bộ xử lý (chậm hơn). Xem thêm phần đặt riêng cho từng mô hình trong
[mục 11](#11-điều-khiển-mô-hình-và-hai-mô-hình-cùng-lúc), trong đó có **Chỉ bộ xử lý**.

### Giới hạn và miễn phí so với trả phí

- Tất cả mô hình trong danh sách đều miễn phí cho mục đích thương mại (giấy phép Apache 2.0 hoặc MIT); mỗi mô hình hiển thị giấy phép riêng của nó.
- Mô hình được tải từ trang của nhà phát hành trên Hugging Face. Host chỉ chấp nhận một danh sách mô hình đáng tin cậy và có chữ ký.
  Nếu không tải được danh sách đó, một thanh thông báo sẽ hiện **Không có danh sách mô hình**; các mô hình đã có trên PC này vẫn dùng được.

### Khắc phục sự cố

- *Không có mô hình nào trong danh sách để tải:* hãy kiểm tra kết nối mạng và nhấn **Thử lại** ở Trang chủ.
- *Việc tải bị dừng:* nhấn **Tiếp tục**; nếu dung lượng trống quá ít, hãy giải phóng bớt dung lượng hoặc đổi thư mục.
- *Mô hình "có thể quá lớn":* hãy chọn một mô hình nhỏ hơn, hoặc hạ mức tải trong Cài đặt > Hiệu năng.

---

## 5. Ứng dụng và quyền

Mở **Thiết bị và ứng dụng** (Ctrl+3).

- **Đang chờ bạn trả lời:** ứng dụng đã xin dùng AI sẽ hiện ở đây và dưới dạng hộp thoại ("Cho phép Voice Portal dùng AI trên
  máy tính này?"). Chọn **Cho phép**, **Không cho phép** hoặc **Quyết định sau**. Hộp thoại cho biết ứng dụng đó là Ứng dụng Portal đã xác minh,
  một ứng dụng đã cài nhưng không phải ứng dụng Portal, hoặc chưa được xác minh (khi đó nó sẽ nêu rõ ứng dụng chạy từ đâu; chỉ cho phép nếu bạn
  tự khởi động nó).
- **Ứng dụng có thể dùng máy chủ AI:** mỗi ứng dụng được phép sẽ hiển thị số yêu cầu trong hôm nay và lần cuối được dùng.
  - **Tạm dừng** sẽ từ chối các yêu cầu mới cho đến khi bạn tiếp tục; ứng dụng vẫn giữ quyền truy cập.
  - **Mức ưu tiên** (Cao, Bình thường, Thấp) quyết định ứng dụng nào được xử lý trước khi nhiều ứng dụng cùng lúc yêu cầu. Yêu cầu tương tác được
    xử lý trước các công việc chạy theo lô, và yêu cầu chờ quá lâu sẽ được nâng lên để ứng dụng có mức ưu tiên thấp không bao giờ bị bỏ rơi.
  - **Gỡ quyền truy cập** chặn ứng dụng cho đến khi bạn cho phép lại. **Hoàn tác** sẽ hiện trong một lát.

Ứng dụng phải xin phép trước khi có thể dùng máy chủ. Máy chủ chỉ lắng nghe trên máy tính này trừ khi bạn bật chia sẻ với thiết bị khác
(mục 9).

[screenshot: Trang Thiết bị và ứng dụng với một ứng dụng đang chờ và một ứng dụng đã được phép]

Nhà phát triển: máy chủ cung cấp API cục bộ tương thích OpenAI tại `http://127.0.0.1:41870` (chat completions có streaming,
embeddings, danh sách model). Xem `api-v1.md`.

**Dữ liệu được lưu ở đâu:** các ứng dụng được phép và mã token của chúng được lưu trong thư mục dữ liệu của máy chủ, được bảo vệ cho tài khoản Windows của bạn.
Gỡ quyền truy cập của một ứng dụng cũng xóa luôn mã token đó.

### Truy cập công cụ

Truy cập công cụ cho phép một script, một trình soạn thảo hoặc một chương trình dòng lệnh trên máy tính này dùng AI tại đây mà không cần thông qua ứng dụng. Tính năng này tắt theo mặc định. Mở **Cài đặt > Truy cập công cụ**, bật nó lên và chọn **Tạo mã**. Kiểm tra tên và các giới hạn (mã được phép làm gì và, nếu bạn muốn, khi nào thì hết hiệu lực), rồi tạo mã. Mã chỉ hiện một lần, nên hãy sao chép nó vào công cụ. Mã chỉ hoạt động trên máy tính này, không bao giờ từ thiết bị khác. **Thu hồi** chặn công cụ ngay lập tức; mã vẫn nằm trong danh sách nhưng bị làm mờ đi.

### Hoạt động với

Hoạt động với cho phép ứng dụng này dùng các mô hình của những ứng dụng khác đã chạy trên PC này, như Ollama, LM Studio hay Jan. Mặc định tính năng này tắt. Mở **Cài đặt > Hoạt động với**, bật **Dùng ứng dụng tôi đã có** và chọn **Tìm lại** để xem ứng dụng nào trong số này đang chạy. Chọn **Thêm** bên cạnh những ứng dụng bạn muốn, hoặc chọn **Thêm thủ công** để nhập một địa chỉ như 127.0.0.1:8080. Các ứng dụng này làm việc qua địa chỉ mà chúng công bố trên PC này, và chỉ nhận địa chỉ trên PC này. Nếu ứng dụng nào đó hỏi khóa API, bạn hãy dán vào một lần: khóa nằm lại trên PC này, được bảo vệ cho tài khoản Windows của bạn và không bao giờ hiện ra nữa. Mỗi ứng dụng cho biết nó có đang chạy hay không và có bao nhiêu mô hình, còn những gì mỗi mô hình làm được thì được mô tả bằng lời; nếu ứng dụng không nói gì, sẽ hiện “Ứng dụng này không báo cáo”, và bạn có thể tự tích vào khả năng đó nếu bạn biết mô hình có khả năng ấy. Sau đó mở **Thiết bị và ứng dụng** và bật **Dùng mô hình từ các ứng dụng bạn chạy, như Ollama** cho từng ứng dụng bạn cho phép; mặc định là tắt. **Xóa** chỉ ngắt kết nối, không có gì bị xóa khỏi ứng dụng kia. Ứng dụng này không có liên quan gì đến các ứng dụng đó; tên của chúng chỉ được dùng để nói rõ ứng dụng này có thể dùng những ứng dụng nào.

### Trình soạn thảo và ứng dụng trò chuyện (MCP), chỉ có trong bản cá nhân

Bản cá nhân có kèm một chương trình nhỏ, `portal-ai-host-mcp.exe`, giúp các trình soạn thảo và ứng dụng trò chuyện hỗ trợ MCP dùng được các mô hình trên PC này. Mở **Cài đặt > Truy cập công cụ**. Trong thẻ **Trình soạn thảo và ứng dụng trò chuyện (MCP)**, chọn **Tạo mã cho MCP** (mã này tích sẵn chat và embeddings, và bạn kiểm tra lại trước khi mã được tạo), rồi chọn **Sao chép cấu hình** và dán đoạn văn bản vào phần cài đặt MCP của ứng dụng. Bạn đặt mã của mình vào chỗ đoạn văn bản ghi “dán mã công cụ của bạn vào đây”: đoạn văn bản sao chép không hề chứa mã nào. Thẻ này cho biết chương trình nằm ở đâu; nếu nó không nằm cạnh ứng dụng thì nó đi kèm với bản cá nhân. Chương trình này chỉ truy cập được PC này, và **Thu hồi** trong phần Truy cập công cụ sẽ dừng nó ngay lập tức.

---

## 6. Dùng thử

**Dùng thử** (Ctrl+4) giúp bạn kiểm tra xem model có hoạt động hay không. Hãy nhập một câu hỏi ngắn rồi nhấn **Hỏi** (hoặc Ctrl+Enter). **Dừng** sẽ kết thúc
phần trả lời, còn **Xóa** sẽ xóa trắng trang. Bạn cũng được gợi ý một số câu hỏi sẵn. Ở đây sẽ hiển thị thời gian chờ đến khi xuất hiện những từ đầu tiên và tốc độ
tính bằng token mỗi giây. Những gì bạn nhập ở đây đều không được lưu lại.

[screenshot: Dùng thử với một câu trả lời và dòng hiển thị thời gian]

---

## 7. Cài đặt Hiệu năng

**Cài đặt > Hiệu năng** giúp AI không làm máy của bạn chậm đi. Thay đổi có hiệu lực ngay lập tức; mô hình không còn vừa sẽ được tải lại với giới hạn mới hoặc được gỡ khỏi bộ nhớ (vẫn nằm trên đĩa). **Đặt lại về mặc định** sẽ khôi phục mục này.

| Cài đặt | Tác dụng | Mặc định |
|---|---|---|
| Hiệu năng | Một thiết lập sẵn: **Êm** (chậm khoảng một nửa nhưng máy vẫn phản hồi tốt), **Cân bằng** (tốc độ tốt, chương trình của bạn được ưu tiên trước), **Nhanh** (phản hồi nhanh nhất, chương trình khác có thể chậm đi), **Tùy chỉnh** | Cân bằng |
| Bộ nhớ tối đa cho AI | AI không dùng nhiều bộ nhớ hơn mức này | 80% bộ nhớ của máy |
| Luôn để trống | Lượng bộ nhớ giữ trống cho các chương trình khác của bạn | Theo thiết lập sẵn |
| Chạy trên | **Tự động** (dùng card đồ họa khi nó phát huy tác dụng), **Card đồ họa** (nhanh nhất, nếu mô hình vừa), **Bộ xử lý** (chậm hơn, để card đồ họa trống cho game) | Tự động |
| Bộ nhớ đồ họa cho AI | Giới hạn trên của bộ nhớ đồ họa mà AI được phép dùng | Theo thiết lập sẵn |
| Nhân xử lý | Dùng ít nhân hơn giúp máy của bạn phản hồi tốt | Theo thiết lập sẵn |
| Mức ưu tiên | **Thấp** (ưu tiên việc của bạn trước) hoặc **Bình thường** | Thấp |
| Mức dùng bộ xử lý tối đa | Giới hạn trên của mức dùng bộ xử lý | Không giới hạn (100%) |
| Giảm tải khi | AI chạy ở mức ưu tiên thấp nhất và dùng nhiều nhất một nửa bộ xử lý, rồi trở lại bình thường khi việc đó kết thúc. Chọn một hoặc nhiều mục: có game hoặc chương trình toàn màn hình đang chạy, máy đang chạy pin, một ứng dụng Portal đang làm việc trực tiếp như đọc chính tả | Chương trình toàn màn hình, pin và ứng dụng đang bận đều bật |

**Lập lịch tác vụ hàng loạt chạy nền** (trong chủ đề Tốc độ và bộ nhớ) điều khiển các công việc nền đang xếp hàng: tạm dừng khi máy chạy pin, tạm dừng khi có game hoặc công việc đồ họa nặng đang chạy, và nếu muốn thì chỉ chạy qua đêm trong khoảng giờ bạn chọn. Chat tương tác, đọc chính tả và các ứng dụng bạn đang dùng không bao giờ phải chờ chúng. Các công việc ảnh và video đang chạy khi Host khởi động lại sẽ được tiếp tục sau đó.

Trong mục **Giải phóng bộ nhớ khi rảnh** ở **Cài đặt > Chung**, bạn chọn **Giữ mô hình được tải**, **Sau 5 phút** hoặc **Sau 10 phút** (mặc định là 10 phút, còn 5 phút khi chạy pin). Mô hình sẽ được tải lại vào lần tới khi có ứng dụng yêu cầu. Giữ mô hình được tải giúp phản hồi nhanh hơn nhưng luôn chiếm bộ nhớ.

Các gợi ý trên thanh trượt cho biết lượng bộ nhớ bạn chọn có đủ cho một mô hình chạy hoàn toàn trên card đồ họa, một phần trên bộ xử lý, hay chỉ trên bộ xử lý, và đề xuất một mô hình nhỏ hơn khi mô hình hiện tại không còn vừa.

[screenshot: Cài đặt > Hiệu năng]

**Khắc phục sự cố:** trả lời chậm trên PC có card đồ họa thường có nghĩa là mô hình chỉ vừa khít một phần với card đồ họa. Hãy chọn mô hình nhỏ hơn, hoặc tăng Bộ nhớ đồ họa cho AI. Nếu PC của bạn bị giật lag khi đang dùng, hãy chọn Êm hoặc giảm Mức dùng bộ xử lý tối đa.

---

## 8. Thông báo

**Cài đặt > Thông báo** điều khiển các thông điệp ngắn của Windows hiện ra khi có việc cần bạn và cửa sổ đang đóng. Chúng im lặng khi một chương trình toàn màn hình đang ở phía trước, và không bao giờ lặp lại quá một lần mỗi vài phút.

| Công tắc | Ý nghĩa |
|---|---|
| Khi tải mô hình xong hoặc lỗi | Bật theo mặc định |
| Khi ứng dụng xin phê duyệt | Bật theo mặc định |
| Khi bộ máy AI dừng hoặc kiểm tra lỗi | Bật theo mặc định |
| Một thiết bị ghép nối hoặc kết nối từ bên ngoài | Bật theo mặc định (các cảnh báo trong [mục 10](#10-thiết-bị-trên-pc-này)) |

Bạn có thể tắt từng cái một cách riêng lẻ. Nút **Đặt lại về mặc định** trên cùng trang này sẽ khôi phục tất cả.

---

## 9. Để thiết bị khác dùng PC này

**Cài đặt > Thiết bị khác.** Mặc định tắt. Khi bật, laptop của chính bạn hoặc một PC khác trong mạng gia đình có thể yêu cầu dùng
AI của PC này. Thiết bị phải được ghép nối bằng mã trước, và mỗi ứng dụng trên đó vẫn cần bạn duyệt.

### Ghép thiết bị

1. Bật **Cho phép thiết bị khác dùng AI của PC này**. Windows có thể hỏi cho phép một quy tắc mạng.
2. Nhấn **Ghép thiết bị**. Một mã và mã QR hiện ra, và **Sao chép liên kết** sẽ sao chép liên kết ghép nối.
3. Trên thiết bị kia, mở ứng dụng Portal của nó (hoặc Portal AI Host ở chế độ client, [mục 12](#12-dùng-pc-ở-nhà-từ-laptop-chế-độ-client)), chọn kết nối với một PC, rồi quét mã, nhập mã hoặc dán liên kết.
4. Nó kiểm tra xem có đang nói chuyện với đúng PC này trước khi gửi bất cứ thứ gì, sau đó hiện tên PC và một dấu vân tay để bạn xác nhận.

Mã chỉ dùng được một lần, trong 5 phút, cho một thiết bị. Những lần thử sai cũng làm mã hết; hãy tạo mã mới bằng **Ghép thiết bị**. **Hủy
ghép nối** sẽ kết thúc nó.

[screenshot: mã ghép nối và mã QR]

### Thiết bị đã ghép

Mỗi thiết bị đã ghép được liệt kê kèm thời gian dùng lần cuối và nút **Xóa**. Xóa một thiết bị sẽ chặn quyền truy cập của nó ngay lập tức,
và các yêu cầu đang gửi dở sẽ kết thúc. Thiết bị đó phải ghép nối lại để dùng tiếp. Tối đa **16** thiết bị có thể được ghép.

### Các cài đặt khác trong thẻ này

- **Cũng truy cập PC này khi ở ngoài nhà** (relay), xem [mục 13](#13-ở-ngoài-nhà-relay-và-khóa-truy-cập-relay). Mặc định: bật khi đã bật tính năng thiết bị khác.
- **Khóa truy cập relay**, xem mục 13. Mặc định: Tắt.
- **Thiết bị được thay thế mô hình**, xem [mục 11](#11-điều-khiển-mô-hình-và-hai-mô-hình-cùng-lúc). Mặc định: Tắt.

**Những gì đi qua mạng:** các yêu cầu và câu trả lời đi qua lại giữa các thiết bị của chính bạn theo dạng mã hóa. Kết nối trong mạng gia đình
dùng một chứng chỉ mà thiết bị đã ghim lại khi ghép nối. Không có gì đi tới máy chủ của chúng tôi, ngoại trừ (tùy chọn) relay mù (mục 13).

**Khắc phục sự cố:** *Một thiết bị không tìm thấy PC này:* kiểm tra cả hai đang ở cùng một mạng, PC này đang thức và host đang chạy. *Mã "không đúng" hoặc "đã hết":* hãy tạo mã mới. *"Không ở trong mạng gia đình của bạn":* trước hết hãy ghép nối một lần ở nhà.

---

## 10. Thiết bị trên PC này

Trang **Thiết bị của PC này** hiển thị một thẻ cho mỗi laptop đã ghép nối. Đây là nơi để xem mỗi laptop đang làm gì và để
giới hạn nó.

[screenshot: Thiết bị trên PC này với hai thẻ thiết bị]

### Một thẻ hiển thị những gì

- Trạng thái (Trực tuyến, Rảnh, Ngoại tuyến), tuyến (Mạng gia đình hoặc Relay (ở ngoài)) và lần cuối được thấy.
- Nó đang chạy gì ngay lúc này, và đang chờ những gì.
- Số yêu cầu và token hôm nay, kèm biểu đồ cột 7 ngày, tính theo từng ứng dụng.
- Mô hình đang được dùng, ai đã nạp nó, cùng tốc độ tính bằng token mỗi giây và thời gian đến byte đầu tiên.

### Các điều khiển

| Điều khiển | Nó làm gì |
|---|---|
| Tạm dừng / Tiếp tục | Tạm dừng cả thiết bị, hoặc một trong các ứng dụng của nó. Laptop sẽ nhận được câu trả lời "đã tạm dừng" rõ ràng và dùng phương án dự phòng của chính nó, nếu bạn đã đặt. |
| Đổi tên | Thay đổi tên hiển thị của thiết bị |
| Giới hạn | Mức ưu tiên, giới hạn mỗi ngày, giờ yên tĩnh và các mô hình được phép (bên dưới) |
| Điều khiển mô hình (nút chuyển) | Cho phép thiết bị này nạp và gỡ mô hình. Xem [phần 11](#11-điều-khiển-mô-hình-và-hai-mô-hình-cùng-lúc) |
| Thu hồi | Gỡ mô hình mà thiết bị này đã nạp. Lựa chọn của chính PC này được áp dụng lại. Không có tệp mô hình nào bị đụng tới. |
| Quên | Xóa thiết bị. Quyền truy cập của nó dừng ngay lập tức và lịch sử sử dụng bị xóa. Các mô hình không bị đụng tới. |

**Giới hạn** (ở dưới nút **Giới hạn** của thẻ, rồi **Lưu**):

- **Cùng mức ưu tiên với các ứng dụng của PC này.** Tắt (mặc định): các ứng dụng của chính PC này được đi trước. Bật: thiết bị xếp chờ cùng hàng.
- **Yêu cầu mỗi ngày** và **Token mỗi ngày.** Mặc định: không giới hạn. Khi dùng hết, thiết bị sẽ được báo là hãy quay lại sau
  nửa đêm trên PC này.
- **Giờ yên tĩnh**, với **Từ** và **Đến** (theo giờ của PC này). Thiết bị sẽ không nhận được câu trả lời trong khoảng thời gian đó. Mặc định: tắt.
- **Các mô hình thiết bị này được dùng.** Mặc định: tất cả mô hình.

### Chế độ game

Ở đầu trang. **Mặc định: tắt.** Khi bật, các yêu cầu từ thiết bị khác sẽ được báo là PC này đang bận trong lúc bạn
chơi, để các game giữ được card đồ họa. PC này được tính là đang "chơi game" khi Windows báo có một game toàn màn hình, hoặc khi
một chương trình khác giữ engine 3D của card đồ họa bận ở mức 40% hoặc hơn trong khoảng 10 giây, nên game chạy trong cửa sổ hay
trong cửa sổ không viền cũng được tính. Việc tính dừng khoảng 30 giây sau khi tải kết thúc. Nếu PC của bạn không có
các bộ đếm đồ họa, thì chỉ dùng kiểm tra toàn màn hình. Khi đó laptop sẽ chuyển sang phương án dự phòng như đã đặt trong cài đặt của chính nó.

### Cảnh báo

Một thông báo của Windows hiện ra khi có thiết bị mới ghép nối, và khi một thiết bị kết nối qua relay từ bên ngoài. Tắt chúng
bằng cách đi tới **Cài đặt > Thông báo > Một thiết bị ghép nối hoặc kết nối từ bên ngoài**.

### Dữ liệu

Các số liệu sử dụng chỉ là số đếm (số yêu cầu và số token của từng ứng dụng mỗi ngày, lưu giữ 7 ngày). Không có nội dung câu hỏi hay câu trả lời nào được lưu lại.
**Quên** chỉ xóa tệp dữ liệu sử dụng của thiết bị đó, không xóa gì khác.

---

## 11. Điều khiển mô hình và Hai mô hình cùng lúc

Theo mặc định, một laptop đã ghép nối sẽ dùng bất kỳ mô hình nào PC này đã tải. Bạn có thể cho thiết bị dùng nhiều hơn.

### Điều khiển mô hình

**Cài đặt > Thiết bị khác**, ở hàng của thiết bị: **Điều khiển mô hình** (mặc định: Tắt). Khi bật, laptop có thể:
- tải và xóa tải các mô hình đã cài đặt trên PC này,
- chọn nơi mô hình chạy (Tự động, Card đồ họa, Bộ nhớ hệ thống hoặc Chỉ bộ xử lý),
- chọn mô hình nào của PC này mà từng ứng dụng của chính nó sử dụng.

Thiết bị chưa bao giờ có thể tải xuống, xóa, kiểm tra hay nhập mô hình, thay đổi cài đặt hay động vào tệp của bạn, dù có hay không có quyền này.
Tắt nó đi là lần gọi tiếp theo từ thiết bị sẽ bị từ chối. Xóa thiết bị sẽ xóa luôn quyền này, và ghép nối lại không
khôi phục nó.

PC hiển thị ai đã tải gì: "Đã tải bởi <device>: <model> (card đồ họa)". **Thu hồi** (trên thẻ và trong Cài đặt)
sẽ xóa tải mô hình mà thiết bị đã tải. Lựa chọn riêng của PC này trở lại và được tải ở lần yêu cầu tiếp theo.

### Hai mô hình cùng lúc

Với Điều khiển mô hình, một laptop có thể giữ thêm mô hình thứ hai đã tải trên PC này, ví dụ một mô hình trên card đồ họa và một
mô hình trong bộ nhớ hệ thống.
- Mô hình của bạn vẫn ở khe thứ nhất. Mô hình của thiết bị vào khe thứ hai, nên thiết bị chưa bao giờ đẩy mô hình của bạn ra
  chỉ để lấy mô hình riêng của mình.
- Mỗi khe có hàng đợi riêng, nên hai mô hình có thể trả lời cùng lúc. Yêu cầu gọi tên mô hình thứ hai sẽ đến nó;
  mọi yêu cầu khác đến mô hình của bạn.
- Trước khi tải, host tính lượng tài nguyên khe kia đang dùng so với giới hạn của bạn. Mô hình thứ hai không đủ chỗ sẽ bị
  từ chối ("không đủ bộ nhớ"). Không có gì bị dừng một cách âm thầm.
- Lựa chọn của bạn luôn được ưu tiên. Nếu bạn chọn mô hình khác, xóa tải một mô hình, hoặc mô hình của bạn cần bộ nhớ,
  mô hình của thiết bị sẽ bị dừng và thiết bị sẽ được thông báo.
- Mô hình thứ hai của thiết bị chưa bao giờ được giữ ở trạng thái đã tải vĩnh viễn; nó được xóa tải như bình thường khi không dùng đến.
- **Chỉ bộ xử lý** chạy mô hình không có lớp đồ họa, dùng khoảng một nửa bộ xử lý, ví dụ một mô hình phụ trên
  bộ xử lý trong khi mô hình khác dùng card đồ họa.

[screenshot: Trang Mô hình với hai mô hình do hai chủ sở hữu khác nhau tải]

### Thiết bị được thay thế mô hình

**Cài đặt > Thiết bị khác > Thiết bị được thay thế mô hình** (mặc định: Tắt). Tắt: thiết bị không thể xóa tải mô hình mà
các ứng dụng của bạn đang dùng. Bật: thiết bị làm được điều đó, và các ứng dụng của bạn sẽ tải lại mô hình của chúng ở lần yêu cầu tiếp theo. Với hai thiết bị, thiết bị tải trước
giữ mô hình của mình.

---

## 12. Dùng PC ở nhà từ laptop (chế độ client)

Chế độ client khiến Portal AI Host trên laptop dùng AI của một PC khác của bạn thay vì tự chạy mô hình. Các ứng dụng trên laptop vẫn hoạt động như trước.

### Thiết lập

1. Trên PC ở nhà, bật **Cho phép thiết bị khác dùng AI của PC này** rồi nhấn **Ghép thiết bị** ([mục 9](#9-để-thiết-bị-khác-dùng-pc-này)). Nhấn **Sao chép liên kết** và gửi liên kết đó sang laptop.
2. Trên laptop, mở **Cài đặt > PC ở nhà** (hoặc chọn **Dùng PC ở nhà của tôi** trong cửa sổ chào mừng).
3. Trong **AI chạy ở đâu**, chọn **Dùng PC ở nhà của tôi**. Cửa sổ **Dùng PC ở nhà của tôi** sẽ mở ra. Dán liên kết bằng **Dán liên kết**, nhấn **Tiếp theo**, kiểm tra tên PC và dấu vân tay, rồi nhấn **Ghép nối**. Đặt tên cho laptop.
4. Trang chủ giờ hiển thị tên PC và một trạng thái: **Đã kết nối - mạng gia đình**, **Đã kết nối - qua relay**, **Đang kết nối...** hoặc **Không kết nối được**.

[screenshot: cửa sổ ghép nối trên laptop]

### Cài đặt (Cài đặt > PC ở nhà)

| Thiết lập | Lựa chọn | Mặc định |
|---|---|---|
| AI chạy ở đâu | PC này / Dùng PC ở nhà của tôi | PC này |
| Nếu không kết nối được PC ở nhà | **Không** (ứng dụng dùng AI tích hợp sẵn của chúng) / **Dùng mô hình của laptop này** (tải khi cần) | Không |
| Kết nối khi ở ngoài nhà | **Tự động** / **Thủ công** (khi đó công tắc **Dùng relay** chỉ áp dụng cho phiên này và sẽ đặt lại khi ứng dụng đóng) | Tự động |

- Lần đầu không kết nối được PC ở nhà, bạn sẽ được hỏi một lần nên làm gì; bạn có thể đổi lại ở đây bất cứ lúc nào.
- **Ghép PC** để ghép lại; **Hủy ghép** sẽ quên PC này (các mô hình và bản tải vẫn giữ nguyên); **Đổi PC** (ở Trang chủ) mở các cài đặt này; **Chạy AI tại đây** (ở Trang chủ) thoát khỏi chế độ client và vẫn lưu lại việc ghép nối.
- Nếu PC ở nhà cấp quyền Điều khiển mô hình, **Mô hình trên <tên PC>** sẽ hiện ra cùng các nút Tải, Gỡ và đặt vị trí, cộng thêm **Mô hình PC cho từng ứng dụng**. Nếu không có quyền này, trang sẽ báo "Hãy nhờ chủ sở hữu của <tên PC> bật Điều khiển mô hình cho laptop này".
- Laptop ở chế độ client không nhận kết nối từ thiết bị khác và không thể làm trung gian để tới PC ở nhà của bạn.

### Chuyện gì xảy ra với các mô hình riêng của laptop này

Khi vào chế độ client, mô hình đang tải trên laptop sẽ được gỡ ra để giải phóng bộ nhớ. Các tệp mô hình, bản tải và thư mục mô hình không bị đụng tới. Khi ra khỏi chế độ này, mô hình sẽ được tải lại khi bạn yêu cầu.

### Khắc phục sự cố

- **Không kết nối được:** kiểm tra xem PC ở nhà đã bật và có cùng mạng hay chưa, hoặc hãy bật relay.
- **"Laptop này đã bị xóa khỏi PC":** PC ở nhà đã xóa máy này. Hãy chọn **Ghép lại**.
- **"Danh tính của <PC> đã thay đổi":** chứng chỉ của PC không còn khớp với thông tin laptop đã lưu. Nếu bạn không
  ngờ tới điều này, đừng ghép lại. Ngược lại, hãy hủy ghép rồi ghép lại.
- **Ghép nối từ xa thất bại:** trước hết hãy ghép nối một lần ở nhà; liên kết ghép nối phải trỏ tới một địa chỉ trong mạng nhà bạn.
- **Đã tạm dừng, đang trong giờ yên tĩnh, có game đang chạy hoặc đã dùng hết giới hạn hằng ngày:** PC sẽ cho laptop biết lý do; laptop sẽ dùng phương án dự phòng của mình.

**Nơi thông tin được lưu:** laptop giữ thông tin ghép nối trong thư mục dữ liệu của host, tại `client\`. Khóa thiết bị và các token
được bảo vệ dành cho tài khoản Windows của bạn. **Hủy ghép** sẽ xóa chúng. Bản sao lưu của thư mục này không thể khôi phục trên một tài khoản Windows khác.

---

## 13. Ở ngoài nhà: relay và khóa truy cập relay

Relay giúp một thiết bị đã ghép nối truy cập được PC của bạn từ bất cứ đâu. **Cài đặt > Thiết bị khác > Cũng truy cập PC này khi ở ngoài nhà.**

- PC của bạn kết nối ra một dịch vụ relay nhỏ. Relay chỉ chuyển những dữ liệu đã được xáo trộn mà nó không đọc được, và không lưu lại bất kỳ nội dung nào. Mỗi thiết bị vẫn phải được ghép nối và ký trên mọi yêu cầu.
- Dòng trạng thái sẽ hiển thị **Có thể truy cập khi ở ngoài nhà**, **Chỉ trong mạng gia đình**, **Đang kết nối tới relay...** hoặc **Không thể kết nối tới relay**.
- Nó hoạt động qua cổng web thông thường, nên hầu hết mạng ở văn phòng đều cho phép.
- **Thiết bị công ty:** nội dung công việc sẽ đi vào PC cá nhân của bạn. Hãy kiểm tra nội quy của công ty trước nhé.

### Khóa truy cập relay

**Cài đặt > Thiết bị khác > Khóa truy cập relay** (mặc định: tắt). Khi bật, chỉ những thiết bị được ghép nối bằng khóa có trong mã ghép nối mới truy cập được PC này qua relay, nhờ đó ngăn người lạ dùng hết số slot relay dành cho PC của bạn.

- Hãy bật nó **trước khi ghép nối**. Các thiết bị đã ghép nối trước đó phải ghép nối lại để dùng relay (mạng gia đình vẫn hoạt động bình thường).
- **Khóa mới** sẽ tạo một khóa mới sau khi bạn xác nhận. Mọi thiết bị đã ghép nối đều phải ghép nối lại để dùng relay; còn ở nhà thì không có gì thay đổi. Xóa một thiết bị không làm thay đổi khóa, nên hãy dùng **Khóa mới** sau khi xóa một thiết bị mà bạn không tin tưởng.
- Nếu không sử dụng được tệp khóa, relay sẽ ở trạng thái tắt thay vì mở, và mạng gia đình vẫn hoạt động. Một tệp khóa bị hỏng sẽ được lưu riêng với tên `.bad` và không bao giờ bị ghi đè.
- Nếu công tắc không giữ được trạng thái bật, có thể dịch vụ relay cần được cập nhật ở phía họ. Bạn hãy tắt công tắc đi lần nữa.

**Giới hạn:** relay giới hạn tốc độ và khối lượng dữ liệu mà một thiết bị có thể gửi, để một thiết bị không làm quá tải dịch vụ. Mức sử dụng bình thường thấp hơn các giới hạn này rất nhiều.

---

## 14. Quyền riêng tư và báo cáo lỗi

- **Không có phân tích hay theo dõi mức sử dụng.** Chỉ có báo cáo lỗi mới rời khỏi PC của bạn, và chỉ khi bạn bật nó lên.
- **Văn bản của bạn vẫn ở trên máy của bạn.** Các câu hỏi và câu trả lời không bao giờ được host lưu lại hay ghi log. Log chỉ chứa số lượng,
  thời gian và trạng thái.
- **Báo cáo lỗi được bật theo mặc định và bạn có thể tắt đi.** Nếu cửa sổ hoặc host chạy nền bị lỗi, một báo cáo ngắn
  sẽ giúp chúng tôi khắc phục. Bạn có thể tắt bất cứ lúc nào trong **Cài đặt > Quyền riêng tư > Gửi báo cáo lỗi**; nó tắt ngay lập tức.
  Cửa sổ chào mừng cũng có lựa chọn này, được tích sẵn theo mặc định, trước khi bất cứ thứ gì được gửi đi.
  - **Được gửi:** loại lỗi và nơi xảy ra lỗi (tên hàm và tên module), phiên bản ứng dụng và Windows, đó có phải là bản build
    từ Store hay không, và lỗi đến từ cửa sổ hay từ host.
  - **Không bao giờ gửi:** câu hỏi hay câu trả lời, bất cứ thứ gì bạn gõ, tên tệp hay đường dẫn thư mục, tên máy tính hoặc
    tên người dùng, những ứng dụng nào dùng host, hay địa chỉ IP của bạn. Nội dung lỗi bị loại bỏ.
  - **Được lưu trong 90 ngày**, sau đó bị xóa.
  - **Dữ liệu được gửi** (Cài đặt > Quyền riêng tư) mở trang quyền riêng tư.
- **Mọi thứ đều được mã hóa** khi rời khỏi PC này để đi tới một thiết bị khác của bạn.
- **Chính sách quyền riêng tư:** Giới thiệu > **Chính sách quyền riêng tư**.
- Có câu hỏi, hoặc muốn yêu cầu xóa một báo cáo: mindthaapp@gmail.com.

[screenshot: Cài đặt > Quyền riêng tư với công tắc báo cáo lỗi]

---

## 15. Dữ liệu của bạn được lưu ở đâu, sao lưu và xóa

Tất cả đều nằm trong thư mục dữ liệu riêng của ứng dụng. **Giới thiệu > Mở thư mục dữ liệu** sẽ mở thư mục này.

| Nội dung | Ở đâu (bên trong thư mục dữ liệu) | Sao lưu? |
|---|---|---|
| Mô hình đã tải | `models\`, hoặc `Portal AI Host Models\` bên trong thư mục bạn chọn trong Cài đặt | Không bắt buộc. Bạn có thể tải lại. Chúng chiếm nhiều dung lượng. |
| Cài đặt | `settings.json` | Có |
| Các ứng dụng được phép và mã token của chúng | Kho ứng dụng của host | Không chuyển được (được bảo vệ cho tài khoản Windows của bạn) |
| Thiết bị đã ghép, giới hạn, thống kê sử dụng | Kho thiết bị của host và một tệp thống kê nhỏ cho mỗi thiết bị | Không chuyển được |
| Ghép nối laptop (chế độ client) | `client\` | Không chuyển được. Hãy ghép lại trên PC mới. |
| Nhật ký | `logs\` (tự xoay vòng, giới hạn 10 MB) | Không |
| Tệp phát hiện cho các ứng dụng | `discovery\host.json` | Không |

**Sao lưu:** đóng Portal AI Host, rồi sao chép thư mục dữ liệu. Cài đặt và mô hình có thể khôi phục bằng cách chép chúng về lại. Quyền
của ứng dụng, các cặp thiết bị và mã token được bảo vệ cho tài khoản Windows của bạn và cho PC của bạn, nên trên PC mới bạn phải cho phép
ứng dụng và ghép thiết bị lại.

**Xóa:**
- *Một mô hình:* **Mô hình > Xóa**. Chỉ những tệp do host tải về mới bị xóa.
- *Tệp còn sót:* **Mô hình > Giải phóng dung lượng**.
- *Một thiết bị:* **Quên** (Thiết bị trên PC này) hoặc **Xóa** (Cài đặt).
- *Quyền truy cập của một ứng dụng:* **Gỡ quyền truy cập** (Thiết bị và ứng dụng).
- *Tất cả:* gỡ cài đặt ứng dụng. Thư mục mô hình tùy chỉnh mà bạn chọn vẫn được giữ nguyên; bạn tự xóa thư mục `Portal AI Host Models`
  bên trong đó nếu muốn xóa hẳn.

Ứng dụng không bao giờ xóa bất cứ thứ gì nó không tạo ra, không bao giờ ghi đè tệp của bạn, và một mô hình bạn tự thêm vào chỉ bị xóa
dưới dạng bản sao của host (tệp gốc của bạn vẫn nguyên vẹn).

---

## HomeLab: các dịch vụ ở nhà tôi có đang chạy không?

Tab HomeLab là bảng trạng thái chỉ đọc dành cho các máy chủ và thiết bị bạn chạy ở nhà, chẳng hạn như máy chủ media hoặc một NAS. Nó chỉ kiểm tra xem từng thiết bị có phản hồi hay không. Nó không bao giờ khởi động, dừng hay thay đổi bất cứ thứ gì trên chúng.

- **Thêm dịch vụ** cho bạn nhập tên, một nhóm (tùy chọn), loại kiểm tra và địa chỉ. Kiểm tra trang web cần địa chỉ http:// hoặc https://. Kiểm tra cổng cần một cổng. Kiểm tra ping sẽ chuyển sang dùng cổng nếu ping bị chặn.
- Mỗi thẻ hiển thị một dấu chấm và một từ (Đang chạy, Chậm, Không phản hồi, Đã tạm dừng, Chưa kiểm tra). Di chuột qua thẻ để xem thời gian phản hồi và lần gần nhất thiết bị chạy. Nhấn Enter trên một thẻ để sửa, Delete để xóa (bạn sẽ được hỏi trước), Alt+Up và Alt+Down để di chuyển thẻ đó.
- Các dịch vụ được kiểm tra khoảng một lần mỗi phút, mỗi lần vài dịch vụ, với thời gian chờ 5 giây. Một dịch vụ chuyển thành "Không phản hồi" sau hai lần kiểm tra thất bại liên tiếp. Bạn nhận một thông báo cho mỗi lần gián đoạn, và việc kiểm tra tạm dừng khi có game hoặc ứng dụng toàn màn hình đang chạy.
- Theo mặc định, chỉ những địa chỉ trong mạng nhà bạn mới được chấp nhận. Với địa chỉ công khai, hãy tích "Địa chỉ này nằm ngoài nhà tôi".
- Danh sách được lưu trong homelab.json trong thư mục dữ liệu của host. File này không bao giờ chứa mật khẩu hay token; nếu một file có chứa thì file đó sẽ không được đọc, và tab sẽ báo cho bạn biết điều đó.

## 16. Phím tắt

| Phím | Thao tác |
|---|---|
| Ctrl+1 | Trang chủ |
| Ctrl+2 | Mô hình |
| Ctrl+3 | Thiết bị và ứng dụng |
| Ctrl+4 | Thiết bị của PC này |
| Ctrl+5 | Dùng thử |
| Ctrl+, | Cài đặt |
| F1 | Giới thiệu |
| Ctrl+Enter | Hỏi, trong Dùng thử |
| Esc | Đóng Có gì mới hoặc một hộp thoại |

Danh sách này cũng có trong menu ứng dụng > **Phím tắt**.

Giao diện: **Cài đặt > Giao diện** cho phép bạn chọn Chủ đề (mặc định: theo cài đặt Windows của bạn), Chất liệu cửa sổ (Mica), Góc
(Bo tròn), Mật độ (Tiêu chuẩn), Cỡ chữ (Bình thường) và Hiệu ứng chuyển động (Theo Windows). Chế độ tương phản cao của Windows luôn dùng
màu hệ thống đặc.

---

## 17. Khắc phục sự cố và câu hỏi thường gặp

**Host báo là không chạy.** Nhấn **Khởi động Portal AI Host** ở Trang chủ. Nếu không khởi động được, hãy khởi động lại PC; nếu vẫn
không xong, hãy cài đặt lại từ Microsoft Store.

**"Một người dùng Windows khác trên PC này đang chạy Portal AI Host."** Hãy nhờ người đó thoát ứng dụng, hoặc đăng nhập bằng tài khoản của họ.

**Câu trả lời chậm.** Xem mục 7. Mô hình quá lớn so với bộ nhớ card đồ họa sẽ chạy một phần trên bộ xử lý.

**Một ứng dụng báo là không có AI nào.** Hãy kiểm tra xem ứng dụng đó đã được cho phép (Thiết bị và ứng dụng), không bị tạm dừng, và đã có mô hình
được cài đặt, đồng thời mô hình không quá lớn so với PC.

**Câu trả lời đầu tiên chậm, những câu sau lại nhanh.** Trước đó mô hình đang "nghỉ". Nó chỉ được tải khi có yêu cầu đầu tiên. Hãy chọn **Giữ lại
mô hình đã tải** trong Cài đặt > Chung để tránh tình trạng này.

**Dữ liệu của tôi có bị gửi đi đâu không?** Không. Các câu hỏi và câu trả lời đều nằm trên thiết bị của bạn. Chỉ có báo cáo sự cố là có thể rời khỏi máy (mục 14), và
bạn có thể tắt chúng đi.

**Tôi có dùng được mà không cần internet không?** Có, sau khi mô hình đã tải về.

**Có mất phí gì không?** Không.

**Tôi nên chọn mô hình nào?** Mô hình được khuyến nghị. Hãy chọn mô hình nhỏ hơn nếu PC của bạn chạy chậm, và lớn hơn nếu bạn muốn
có câu trả lời tốt hơn và máy có đủ bộ nhớ.

**Bản tải về bị kẹt ở bước "Đang kiểm tra bản tải về"?** Hãy chờ một chút. Tệp lớn cần khoảng một phút để kiểm tra.

**Ghép nối báo "quá nhiều thiết bị".** Giới hạn là 16 thiết bị. Hãy xóa một thiết bị.

**Biểu tượng ở khay hệ thống nằm ở đâu?** Nhấn mũi tên gần đồng hồ để hiện các biểu tượng bị ẩn.

Nếu bạn vẫn chưa xử lý được, hãy dùng **Giới thiệu > Sao chép phiên bản**, rồi viết email tới mindthaapp@gmail.com và dán số phiên bản vào
tin nhắn.

---

## 18. Sẽ có sau

Đây là những tính năng đã được lên kế hoạch nhưng hiện chưa có trong ứng dụng.

- **Danh mục mô hình trên trang Mô hình:** được nhóm theo nhiệm vụ (trò chuyện và viết lách, lập trình, suy luận, thị giác, embeddings, giọng nói)
  kèm bộ lọc và tìm kiếm.
- **Chọn xem mô hình nào sẽ trả lời**, và các mô hình nhờ nhau hỗ trợ, trong AI Portal.
- **Phiên bản macOS.**

---

## 19. Hỗ trợ

- **Phản hồi và ý tưởng:** Giới thiệu > **Gửi phản hồi hoặc đề xuất ý tưởng**.
- **Câu hỏi về hỗ trợ và quyền riêng tư:** mindthaapp@gmail.com.
- **Phiên bản:** mục Giới thiệu hiển thị thông tin này, và **Sao chép phiên bản** sẽ chép nó vào bộ nhớ tạm để bạn dán vào tin nhắn.
- **Giấy phép:** Portal AI Host có bao gồm llama.cpp (giấy phép MIT), thành phần giúp chạy các mô hình trên PC của bạn. Các mô hình được tải về theo giấy phép riêng của chúng (Apache 2.0 hoặc MIT). Xem mục Giới thiệu.
