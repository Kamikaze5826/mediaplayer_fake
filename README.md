# MP34

Ứng dụng WPF tiếng Việt và tiếng Anh để nghe MP3, xem MP4 và cắt media offline trên Windows x64.

**English** · MP34 is an offline MP3/MP4 player and media trimmer for Windows x64. Choose **English** in **Ngôn ngữ** and reopen MP34 to switch the interface. Download the portable ZIP from [Releases](https://github.com/Kamikaze5826/mediaplayer_fake/releases) when available.

## Tải và chạy trên Windows x64

Mở [GitHub Releases](https://github.com/Kamikaze5826/mediaplayer_fake/releases), tải `MP34-win-x64.zip` nếu có, giải nén toàn bộ rồi mở `MP34.exe` trong thư mục vừa giải nén. Gói chạy có sẵn .NET Desktop Runtime và LibVLC x64. Tính năng cắt và xuất cần FFmpeg.

Nếu dùng **Code → Download ZIP** hoặc clone repo, hãy làm theo phần **Build và đóng gói** trước. Tệp `MP34.exe` ở gốc repo là trình khởi chạy và cần bản dựng trong `artifacts/mp34-win-x64/`.

Sau khi mở MP34 một lần, nhấp chuột phải vào tệp MP3 hoặc MP4 trong File Explorer rồi chọn **Open with (Mở bằng) → MP34**. Nếu MP34 chưa hiện ở menu con, chọn **Choose another app (Chọn ứng dụng khác)** để xem danh sách. Trong ứng dụng, bấm **Mở tệp…** để xem các ổ đĩa ở **This PC (Máy tính này)**, rồi chọn tệp MP3 hoặc MP4 muốn phát. Bộ lọc **Tất cả tệp** cho phép xem thêm các định dạng khác trong hộp thoại.

Chọn **Giao diện → Sáng** hoặc **Tối** ở góc trên bên phải. Ứng dụng đổi màu ngay và nhớ lựa chọn cho lần mở sau.

Chọn **Ngôn ngữ → Tiếng Việt** hoặc **English** trên thanh đầu cửa sổ. MP34 lưu lựa chọn và áp dụng khi mở lại.

MP34 nhớ thư mục, tệp và vị trí đang phát khi đóng. Lần sau mở lại, bấm **Phát** để tiếp tục.

1. Chọn **Mở thư mục**, rồi nhấp đúp tệp hoặc chọn tệp và bấm **Phát**. App quét các tệp trực tiếp trong thư mục. Chọn **Ngẫu nhiên** để phát hết một lượt xáo trộn trước khi bắt đầu lượt mới.
2. Khi phát MP4, bấm biểu tượng toàn màn hình hoặc nhấn **F11**. Thanh điều khiển tự ẩn sau 2 giây không thao tác. Di chuột để hiện lại, rồi bấm biểu tượng thu nhỏ hoặc nhấn **Esc** hay **F11** để quay lại cửa sổ thường.
3. Bấm **Playlist** trong khung bên trái, rồi chọn một playlist để xem và phát các bài. Dùng **←** để về danh sách playlist hoặc bấm **Tệp trong thư mục** để xem các tệp của thư mục đang mở. Bạn có thể tạo, đổi tên, xóa playlist và thêm, bỏ hoặc sắp xếp tệp ngay trong khung này. App tự lưu tại `%LOCALAPPDATA%\AmAnh\playlists.json`.
4. Chọn **Cắt và xuất**, đặt hai mốc, rồi chọn nơi lưu. MP4 được mã hóa lại để cắt theo mốc đã nhập. Độ chính xác đầu ra phụ thuộc khung hình hoặc khung âm thanh của định dạng.
5. Chọn **Tìm kiếm** hoặc nhấn **Ctrl+F** để tìm theo tên tệp trong thư mục đang mở và các playlist đã lưu. Có thể nhập tiếng Việt có dấu hoặc không dấu, rồi lọc **Nhạc MP3** hoặc **Video MP4**. Nhấp đúp vào kết quả hoặc chọn kết quả và nhấn **Enter** để phát.

Bấm biểu tượng hai mũi tên vòng cạnh nút **Ngẫu nhiên** để đổi chế độ **Tắt lặp → Lặp danh sách → Lặp một bài**. Biểu tượng đổi màu khi bật lặp và hiện số **1** khi lặp bài đang phát.

Rê chuột trên thanh tua để xem mốc thời gian, rồi bấm hoặc kéo nút trượt để chuyển đến mốc muốn phát. Khi tua hoặc chỉnh âm lượng, vị trí hoặc mức âm lượng mới hiện trong chốc lát. Bấm vào vùng hình video để tạm dừng hoặc phát tiếp. Con trỏ tự ẩn sau 2 giây đứng yên trên video và hiện lại khi di chuột.

Khi xem MP4, bấm biểu tượng **Video nổi** cạnh nút toàn màn hình để tách video ra cửa sổ luôn ở trên. Kéo thanh tiêu đề để di chuyển, kéo mép hoặc góc để đổi kích thước trong khoảng 450 × 285 đến 960 × 600 ở tỷ lệ hiển thị 100%. Bấm nút **Đưa video về**, nhấn **Esc** hoặc đóng cửa sổ nổi để tiếp tục xem trong MP34.

## Phím tắt

| Phím | Thao tác |
| --- | --- |
| `Space` | Tạm dừng hoặc tiếp tục tệp đang phát. Khi đang chọn một nút bằng bàn phím, kích hoạt nút đó |
| `←` / `→` | Lùi hoặc tiến 5 giây |
| `↑` / `↓` | Tăng hoặc giảm âm lượng 5 điểm phần trăm |
| `Ctrl+K`, rồi `O` | Xem các ổ đĩa trong **Máy tính này** và chọn thư mục hoặc tệp MP3/MP4 |

## Build và đóng gói

Cần .NET 10 SDK trên Windows. Với bản dựng từ mã nguồn, có thể đặt `ffmpeg.exe` và `ffprobe.exe` x64 cùng tệp giấy phép của gói vào `tools/ffmpeg/` trước khi publish. Chọn bản có `libx264` và `libmp3lame`. Nếu đã có bản phát hành, có thể đặt hai tệp vào thư mục con `ffmpeg/` cạnh `MP34.exe`. App cũng tìm cạnh EXE và trong `PATH`. Tính năng phát hoạt động khi thiếu FFmpeg. [Bộ FFmpeg Essentials cho Windows](https://www.gyan.dev/ffmpeg/builds/)

```powershell
dotnet build AmAnh.slnx -c Release
dotnet publish src/AmAnh/AmAnh.csproj -c Release -r win-x64 --self-contained true -o artifacts/mp34-win-x64
.\tools\launcher\Build-Launcher.ps1
dotnet run --project tests/AmAnh.Tests -c Release -- --wpf
```

Bộ test tạo media mẫu rồi tự dọn tệp. Dùng `--core-only` sau `--` để chạy kiểm thử hàng đợi, mốc thời gian và JSON khi thiếu FFmpeg. Xem [luồng hoạt động](LUONG_HOAT_DONG.md) và [kịch bản kiểm thử](tests/KIEM_THU.md).

Windows 10 22H2 x64 là mục tiêu kiểm thử tương thích của ứng dụng. Bảng hỗ trợ .NET 10 hiện hành của Microsoft liệt kê một số bản Windows 10 LTSC và Enterprise. [Ma trận Windows của .NET](https://learn.microsoft.com/en-us/dotnet/core/install/windows#supported-versions)
