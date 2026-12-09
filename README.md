# Âm Ảnh

Ứng dụng WPF tiếng Việt để nghe MP3, xem MP4 và cắt media offline trên Windows x64.

## Chạy

Nhấp đúp `Mở Âm Ảnh.exe` ở thư mục gốc để mở ứng dụng từ bản phát hành. Bản chạy chính nằm ở `artifacts/AmAnh-win-x64/AmAnh.exe`. Giữ nguyên cả thư mục phát hành khi chuyển sang máy khác. Bản self-contained có sẵn .NET Desktop Runtime, LibVLC x64 và FFmpeg.

Chọn **Giao diện → Sáng** hoặc **Tối** ở góc trên bên phải. Ứng dụng đổi màu ngay và nhớ lựa chọn cho lần mở sau.

1. Chọn **Mở thư mục**, rồi nhấp đúp tệp hoặc chọn tệp và bấm **Phát**. App quét các tệp trực tiếp trong thư mục. Chọn **Ngẫu nhiên** để phát hết một lượt xáo trộn trước khi bắt đầu lượt mới.
2. Dùng **Tạo**, **Thêm tệp**, **Bỏ tệp**, **Lên** và **Xuống** để quản lý playlist. App tự lưu tại `%LOCALAPPDATA%\AmAnh\playlists.json`.
3. Chọn **Cắt và xuất**, đặt hai mốc, rồi chọn nơi lưu. MP4 được mã hóa lại để cắt theo mốc đã nhập. Độ chính xác đầu ra phụ thuộc khung hình hoặc khung âm thanh của định dạng.

## Build và đóng gói

Cần .NET 10 SDK trên Windows. Với bản dựng từ mã nguồn, có thể đặt `ffmpeg.exe` và `ffprobe.exe` x64 cùng tệp giấy phép của gói vào `tools/ffmpeg/` trước khi publish. Chọn bản có `libx264` và `libmp3lame`. Nếu đã có bản phát hành, có thể đặt hai tệp vào thư mục con `ffmpeg/` cạnh `AmAnh.exe`. App cũng tìm cạnh EXE và trong `PATH`. Tính năng phát hoạt động khi thiếu FFmpeg. [Bộ FFmpeg Essentials cho Windows](https://www.gyan.dev/ffmpeg/builds/)

```powershell
dotnet build AmAnh.slnx -c Release
dotnet publish src/AmAnh/AmAnh.csproj -c Release -r win-x64 --self-contained true -o artifacts/AmAnh-win-x64
.\tools\launcher\Build-Launcher.ps1
dotnet run --project tests/AmAnh.Tests -c Release -- --wpf
```

Bộ test tạo media mẫu rồi tự dọn tệp. Dùng `--core-only` sau `--` để chạy kiểm thử hàng đợi, mốc thời gian và JSON khi thiếu FFmpeg. Xem [luồng hoạt động](LUONG_HOAT_DONG.md) và [kịch bản kiểm thử](tests/KIEM_THU.md).

Windows 10 22H2 x64 là mục tiêu kiểm thử tương thích của ứng dụng. Bảng hỗ trợ .NET 10 hiện hành của Microsoft liệt kê một số bản Windows 10 LTSC và Enterprise. [Ma trận Windows của .NET](https://learn.microsoft.com/en-us/dotnet/core/install/windows#supported-versions)
