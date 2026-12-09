# Kiểm thử Âm Ảnh

Từ thư mục gốc, chạy `dotnet run --project tests/AmAnh.Tests -c Release -- --wpf` trong phiên Windows có desktop. Kiểm thử dùng dữ liệu tạm riêng và tự tạo MP3/MP4 qua FFmpeg. Tham số đường dẫn thư mục FFmpeg có thể đặt sau `--`. Bỏ `--wpf` để chỉ chạy kiểm thử xử lý file. Dùng `--core-only` cho kiểm thử không cần FFmpeg.

| Ca kiểm thử tự động | Kết quả mong đợi |
| --- | --- |
| Quét thư mục Unicode có MP3, MP4 và TXT | Hiện MP3/MP4 đúng thứ tự, bỏ qua TXT |
| Hàng đợi thường và ngẫu nhiên | Chuyển đúng mục, không lặp mục trong mỗi lượt ngẫu nhiên, lịch sử bài trước hoạt động |
| Phát MP3 → MP4 → MP3 trong cửa sổ WPF | Tự chuyển cả hai chiều, MP3 có tên bài và MP4 có đầu ra video |
| Tạm dừng, phát tiếp, tua và chỉnh âm lượng | LibVLC cập nhật trạng thái, vị trí và âm lượng |
| Tệp hỏng và đường dẫn mất | Báo lỗi và phát tệp hợp lệ theo sau |
| Lưu playlist và tạo lại cửa sổ WPF | Đọc lại tên, đường dẫn Unicode và thứ tự |
| Đổi Sáng/Tối và tạo lại cửa sổ WPF | Đổi màu ngay, hộp thoại dùng cùng giao diện và khôi phục lựa chọn khi mở lại |
| Cắt MP4, cắt MP3 và tách MP3 ở mốc 0,55–1,80 giây | Đúng loại luồng, thời lượng sai khác dưới 85 ms với media mẫu, nguồn giữ nguyên |
| MP4 không có tiếng, mốc sai và đích trùng nguồn | Hiện lỗi và giữ tệp hiện có |
| Đích tồn tại, lỗi ghi đè, hủy sau khi nhận tiến độ | Bắt buộc xác nhận ghi đè, giữ đích cũ khi lỗi/hủy và dọn tệp tạm |

## Kiểm tra bản phát hành trên máy đích

1. Mở `AmAnh.exe` từ thư mục phát hành trên Windows 10 22H2 x64 và Windows 11 x64. Thử trên máy i3-1215U, RAM 16 GB và kiểm tra thêm thiết bị AMD. Ghi lại phiên bản Windows, loại codec và kết quả giải mã/phát hình.
2. Nhấp đúp tệp, thử nút bài trước/sau, kéo thanh tua và chỉnh âm lượng. Xác nhận hình và tiếng bằng mẫu có cả hai luồng.
3. Tạo, đổi tên, thêm, bỏ và đổi thứ tự tệp. Thoát hẳn app rồi mở lại. Kiểm tra thứ tự và thử xóa playlist.
4. Chạy ba kiểu xuất qua hộp thoại. Thử lấy hai mốc từ trình phát, từ chối và chấp nhận ghi đè, rồi hủy một lượt xuất video dài. Kiểm tra tệp nguồn, tệp đích và các tệp tạm trong thư mục đích.
5. Dùng một bản sao không có thư mục `ffmpeg` trên máy chưa có FFmpeg trong `PATH`. Kiểm tra phát media vẫn chạy và cửa sổ cắt báo đúng tên công cụ còn thiếu.
6. Kiểm tra biểu tượng đĩa than của `Mở Âm Ảnh.exe` trong Explorer. Nhấp đúp từ thư mục gốc và xác nhận ứng dụng mở trực tiếp. Nếu kiểm tra bằng bản sao tệp mở ở thư mục riêng, xác nhận thông báo khi thiếu `AmAnh.exe`.

## Kết quả chạy tại workspace

Ngày 09/12/2026, các ca tự động với `--wpf` đã qua trên Windows 11 x64 build 26300, Intel Core i3-1215U và 16 GB RAM. Log LibVLC xác nhận dùng D3D11VA trên Intel UHD Graphics khi phát MP4 mẫu. Kiểm tra trực tiếp trên Windows 10 22H2 và thiết bị AMD vẫn còn trong danh sách kiểm tra bản phát hành.

Đã trích xuất và kiểm tra biểu tượng đĩa than nhúng trong tệp mở. Chạy `Mở Âm Ảnh.exe` đã mở đúng cửa sổ WPF từ bản phát hành trong workspace.
