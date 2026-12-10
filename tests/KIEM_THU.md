# Kiểm thử MP34

Từ thư mục gốc, chạy `dotnet run --project tests/AmAnh.Tests -c Release -- --wpf` trong phiên Windows có desktop. Kiểm thử dùng dữ liệu tạm riêng và tự tạo MP3/MP4 qua FFmpeg. Tham số đường dẫn thư mục FFmpeg có thể đặt sau `--`. Bỏ `--wpf` để chỉ chạy kiểm thử xử lý file. Dùng `--core-only` cho kiểm thử không cần FFmpeg.

| Ca kiểm thử tự động | Kết quả mong đợi |
| --- | --- |
| Quét thư mục Unicode có MP3, MP4 và TXT | Hiện MP3/MP4 đúng thứ tự, bỏ qua TXT |
| Hàng đợi thường và ngẫu nhiên | Chuyển đúng mục, không lặp mục trong mỗi lượt ngẫu nhiên, lịch sử bài trước hoạt động |
| Chuyển chế độ lặp trên thanh điều khiển | Lặp một bài về đầu bài và hiện số 1, lặp danh sách quay lại bài đầu, tắt lặp dừng cuối danh sách khi phát theo thứ tự |
| Phát MP3 → MP4 → MP3 trong cửa sổ WPF | Tự chuyển cả hai chiều, MP3 có tên bài và MP4 có đầu ra video |
| Bật và thoát toàn màn hình khi phát MP4 | Giữ vị trí phát, hiện thanh biểu tượng, tự ẩn khi chuột đứng yên, hiện lại khi di chuột và khôi phục giao diện khi thoát |
| Để con trỏ đứng yên trên video | Con trỏ ẩn sau 2 giây ở cửa sổ thường và toàn màn hình, hiện lại khi di chuột hoặc rời vùng video |
| Chuyển MP4 giữa cửa sổ chính, cửa sổ nổi và toàn màn hình | Giữ vị trí và trạng thái phát, giới hạn kích thước cửa sổ nổi, tiếp tục hiển thị khi thu nhỏ MP34 và đưa video về khi đóng |
| Tạm dừng, phát tiếp, tua và chỉnh âm lượng | LibVLC cập nhật trạng thái, vị trí và âm lượng. Bấm vào hình MP4 để đổi trạng thái phát. Rê thanh tua hiện mốc xem trước, còn thao tác tua và chỉnh âm lượng hiện giá trị mới |
| Nhấn Space trên nút điều khiển đang có focus | Để nút nhận phím Space. Khi focus ở vùng phát, Space tạm dừng hoặc phát tiếp |
| Đóng rồi mở lại khi đang xem video | Nạp lại thư mục, chọn video lần trước và phát tiếp từ vị trí đã lưu sau khi bấm Phát |
| Tệp hỏng và đường dẫn mất | Báo lỗi và phát tệp hợp lệ theo sau |
| Tạo, đổi tên, sắp xếp và bỏ tệp trong khung playlist | Lưu thay đổi, giữ tệp gốc và đọc lại tên, đường dẫn Unicode, thứ tự khi mở lại |
| Chuyển giữa danh sách playlist, bài trong playlist và tệp trong thư mục | Điều hướng trong cửa sổ chính và giữ hàng đợi đang phát khi đổi mục xem |
| Đổi Sáng/Tối và tạo lại cửa sổ WPF | Đổi màu ngay, hộp thoại dùng cùng giao diện và khôi phục lựa chọn khi mở lại |
| Chọn English rồi mở lại MP34 | Lưu ngôn ngữ, dịch cửa sổ chính và hộp thoại xuất, cho phép chuyển lại tiếng Việt |
| Cắt MP4, cắt MP3 và tách MP3 ở mốc 0,55–1,80 giây | Đúng loại luồng, thời lượng sai khác dưới 85 ms với media mẫu, nguồn giữ nguyên |
| MP4 không có tiếng, mốc sai và đích trùng nguồn | Hiện lỗi và giữ tệp hiện có |
| Đích tồn tại, lỗi ghi đè, hủy sau khi nhận tiến độ | Bắt buộc xác nhận ghi đè, giữ đích cũ khi lỗi/hủy và dọn tệp tạm |

## Kiểm tra bản phát hành trên máy đích

1. Mở `MP34.exe` từ thư mục phát hành trên Windows 10 22H2 x64 và Windows 11 x64. Thử trên máy i3-1215U, RAM 16 GB và kiểm tra thêm thiết bị AMD. Ghi lại phiên bản Windows, loại codec và kết quả giải mã/phát hình.
2. Nhấp đúp tệp, thử nút bài trước/sau, kéo thanh tua và chỉnh âm lượng. Xác nhận hình và tiếng bằng mẫu có cả hai luồng.
3. Bấm **Playlist**, chọn một playlist rồi kiểm tra các bài và nút **←**. Thử tạo, đổi tên, thêm, bỏ và đổi thứ tự tệp trong khung bên trái. Phát playlist, bấm **Tệp trong thư mục** và kiểm tra danh sách thư mục hiện lại trong khi playlist vẫn phát. Thoát app rồi mở lại để kiểm tra thứ tự và thử xóa playlist.
4. Chạy ba kiểu xuất qua hộp thoại. Thử lấy hai mốc từ trình phát, từ chối và chấp nhận ghi đè, rồi hủy một lượt xuất video dài. Kiểm tra tệp nguồn, tệp đích và các tệp tạm trong thư mục đích.
5. Dùng một bản sao không có thư mục `ffmpeg` trên máy chưa có FFmpeg trong `PATH`. Kiểm tra phát media vẫn chạy và cửa sổ cắt báo đúng tên công cụ còn thiếu.
6. Kiểm tra biểu tượng đĩa than của `MP34.exe` trong Explorer. Nhấp đúp từ thư mục gốc và xác nhận ứng dụng mở trực tiếp. Kiểm tra thông báo khi chạy bản sao tệp mở ở thư mục thiếu bản phát hành.
7. Khi phát MP4, dùng biểu tượng toàn màn hình hoặc **F11**. Kiểm tra các biểu tượng ở đáy video, chờ 2 giây để thanh điều khiển tự ẩn và di chuột để hiện lại. Thử thoát bằng biểu tượng thu nhỏ, **Esc** và **F11**.

## Kết quả chạy tại workspace

Ngày 09/12/2026, các ca tự động với `--wpf` đã qua trên Windows 11 x64 build 26300, Intel Core i3-1215U và 16 GB RAM. Log LibVLC xác nhận dùng D3D11VA trên Intel UHD Graphics khi phát MP4 mẫu. Kiểm tra trực tiếp trên Windows 10 22H2 và thiết bị AMD vẫn còn trong danh sách kiểm tra bản phát hành.

Đã trích xuất và kiểm tra biểu tượng đĩa than nhúng trong tệp mở. Chạy `Mở mp34.exe` đã mở đúng cửa sổ WPF từ bản phát hành trong workspace.
