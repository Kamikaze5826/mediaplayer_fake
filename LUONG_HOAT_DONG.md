# Luồng hoạt động của mp34

Cập nhật tệp này trong cùng thay đổi khi sửa luồng giao diện, hàng đợi, cách lưu playlist, quy trình xuất hoặc vị trí công cụ. Cập nhật kịch bản kiểm thử tương ứng trong `tests/KIEM_THU.md`.

## Khởi động và phát

Tệp `Mở mp34.exe` có biểu tượng đĩa than và mở `artifacts/mp34-win-x64/mp34.exe` từ thư mục gốc. Nếu đặt tệp mở trong thư mục phát hành, nó tìm `mp34.exe` bên cạnh. Khi thiếu ứng dụng đích, tệp mở hiển thị hướng dẫn thay vì thoát im lặng. Dữ liệu vẫn nằm trong `%LOCALAPPDATA%\AmAnh` để đọc được playlist và lựa chọn giao diện đã lưu trước khi đổi tên.

### Giao diện sáng và tối

Cửa sổ chính đọc `%LOCALAPPDATA%\AmAnh\theme.txt` trước khi hiển thị và dùng giao diện sáng nếu chưa có lựa chọn. Ô **Giao diện** đổi bảng màu ngay trong cửa sổ chính và các hộp thoại của ứng dụng, rồi lưu lựa chọn cho lần mở sau. Vùng phát video giữ nền tối và hiển thị đĩa than cùng tên bài khi phát MP3.

### Phát media

1. `App` mở `MainWindow`. Cửa sổ đọc `%LOCALAPPDATA%\AmAnh\playlists.json`, khởi tạo LibVLC và gắn trình phát vào vùng video. LibVLC ưu tiên giải mã phần cứng khi hỗ trợ và dùng giải mã phần mềm khi cần.
2. **Mở thư mục** chạy quét nền, lọc MP3/MP4 theo phần mở rộng và sắp xếp theo tên. Quét mới thay thế quét cũ. Nhấp đúp, nhấn Enter hoặc dùng **Phát** để chọn tệp từ danh sách đang xem.
3. `MainWindow` hiển thị tên bài MP3 hoặc vùng video MP4. Đồng hồ cập nhật thanh tua và thời lượng. **Tạm dừng** giữ vị trí, **Phát** tiếp tục từ vị trí đó. **Bài trước** và **Bài sau** điều khiển hàng đợi đang phát.
4. Khi LibVLC báo hết tệp, cửa sổ chuyển sang mục kế tiếp. Khi tệp thiếu hoặc báo lỗi, cửa sổ giữ thông báo và thử mục kế tiếp còn lại. Chế độ theo thứ tự dừng ở cuối. Chế độ ngẫu nhiên tiêu thụ từng mục trong một lượt xáo trộn, rồi tạo lượt mới. Nút bài trước trong chế độ ngẫu nhiên đi lùi theo lịch sử.
5. Khi người dùng đổi danh sách đang xem, mục hiện tại tiếp tục phát. Chọn phát trong danh sách mới để đổi hàng đợi. Chỉnh nội dung hàng đợi đang phát cập nhật thứ tự theo playlist mới. Đổi nội dung khi bật ngẫu nhiên tạo lượt xáo trộn mới.

## Playlist riêng

1. Chọn playlist ở ô danh sách, rồi tạo, đổi tên, xóa, thêm, bỏ hoặc đổi thứ tự tệp. Playlist lưu đường dẫn tuyệt đối theo thứ tự. Xóa playlist có hộp xác nhận.
2. `PlaylistStore` ghi JSON vào tệp tạm cùng thư mục, sau đó thay dữ liệu cũ. Cửa sổ chỉ cập nhật danh sách sau khi lưu thành công. Khi dữ liệu cũ không đọc được, ứng dụng báo lỗi và giữ dữ liệu trên đĩa để người dùng khôi phục.

## Cắt và xuất

1. **Cắt và xuất** tìm hai công cụ trong thư mục con `ffmpeg`, thư mục ứng dụng, rồi `PATH`. Hộp thoại dùng tệp đang chọn hoặc đang phát làm nguồn ban đầu. Có thể chọn tệp khác.
2. `ffprobe` đọc thời lượng và luồng. Người dùng chọn cắt MP4, cắt MP3 hoặc tách MP3 từ MP4 tùy nguồn, nhập hai mốc hoặc lấy thời gian phát nếu trùng tệp. Hộp thoại hiển thị độ dài và báo mốc sai hoặc luồng còn thiếu.
3. Người dùng chọn đường dẫn đích và xác nhận nếu tệp đã tồn tại. `MediaExporter` kiểm tra lại nguồn, mốc và luồng, giữ nguồn mở ở chế độ đọc trong suốt tác vụ, rồi chạy FFmpeg không hiện cửa sổ. MP4 dùng H.264 và AAC nếu có âm thanh. MP3 dùng LAME.
4. FFmpeg ghi vào tệp tạm cùng thư mục đích và gửi tiến độ qua stdout. Sau khi tiến trình thành công và `ffprobe` đọc được đúng luồng đầu ra, app mới chuyển tệp tạm sang tên đích. Khi hủy, app dừng tiến trình và chờ dọn tệp tạm. Khi lỗi, app dọn tệp tạm và giữ tệp đích cũ.
