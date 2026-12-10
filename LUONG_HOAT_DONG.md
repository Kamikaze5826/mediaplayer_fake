# Luồng hoạt động của MP34

Cập nhật tệp này trong cùng thay đổi khi sửa luồng giao diện, hàng đợi, cách lưu playlist, quy trình xuất hoặc vị trí công cụ. Cập nhật kịch bản kiểm thử tương ứng trong `tests/KIEM_THU.md`.

## Khởi động và phát

Tệp `MP34.exe` có biểu tượng đĩa than và mở `artifacts/mp34-win-x64/MP34.exe` từ thư mục gốc. Khi thiếu bản phát hành, tệp mở hiển thị hướng dẫn tìm thư mục `artifacts`. Ứng dụng đọc playlist và giao diện đã lưu từ `%LOCALAPPDATA%\AmAnh`.

### Giao diện sáng và tối

Cửa sổ chính đọc `%LOCALAPPDATA%\AmAnh\theme.txt` trước khi hiển thị và dùng giao diện sáng nếu chưa có lựa chọn. Ô **Giao diện** đổi bảng màu ngay trong cửa sổ chính và các hộp thoại của ứng dụng, rồi lưu lựa chọn cho lần mở sau. Vùng phát video giữ nền tối và hiển thị đĩa than cùng tên bài khi phát MP3.

### Ngôn ngữ giao diện

MP34 đọc `language.txt` trong `%LOCALAPPDATA%\AmAnh` trước khi tạo giao diện và dùng tiếng Việt nếu chưa có lựa chọn. Chọn **Tiếng Việt** hoặc **English** trên thanh đầu cửa sổ để lưu cho lần mở tiếp theo. Hộp thoại chọn tệp của Windows dùng ngôn ngữ hiển thị của hệ điều hành cho các nút chuẩn.

### Phát media

1. `App` mở `MainWindow`, khởi tạo LibVLC và gắn trình phát vào vùng video. LibVLC ưu tiên giải mã phần cứng khi hỗ trợ và dùng giải mã phần mềm khi cần.
2. **Mở thư mục** chạy quét nền, lọc MP3/MP4 theo phần mở rộng và sắp xếp theo tên. Quét mới thay thế quét cũ. Nhấp đúp, nhấn Enter hoặc dùng **Phát** để chọn tệp từ danh sách đang xem.
3. `MainWindow` hiển thị tên bài MP3 hoặc vùng video MP4. Đồng hồ cập nhật thanh tua và thời lượng. Rê chuột trên thanh tua để xem mốc, bấm để tua ngay hoặc kéo nút trượt rồi thả để tua. Khi tua hoặc chỉnh âm lượng, cửa sổ hiện mốc hoặc mức âm lượng mới rồi làm mờ thông báo. Bấm vào vùng hình MP4 để tạm dừng hoặc phát tiếp. **Bài trước** và **Bài sau** điều khiển hàng đợi đang phát.
4. Khi LibVLC báo hết tệp, cửa sổ chuyển sang mục kế tiếp. Phát theo thứ tự dừng ở cuối khi tắt lặp. **Lặp danh sách** quay lại mục đầu. **Lặp một bài** phát lại tệp hiện tại từ đầu khi bài kết thúc. Các nút chuyển bài vẫn thao tác trên hàng đợi. Khi tệp thiếu hoặc báo lỗi, cửa sổ giữ thông báo và thử các mục kế tiếp còn lại. Chế độ ngẫu nhiên tiêu thụ từng mục trong một lượt xáo trộn, rồi tạo lượt mới. Nút bài trước trong chế độ ngẫu nhiên đi lùi theo lịch sử.
5. Khung bên trái chuyển giữa các tệp của thư mục đang mở, danh sách playlist đã lưu và các tệp của playlist được chọn. Việc đổi danh sách đang xem giữ phiên phát hiện tại. Phát một tệp từ danh sách đang xem chuyển hàng đợi sang danh sách đó.
6. Với MP4, biểu tượng toàn màn hình hoặc **F11** mở rộng vùng video mà vẫn giữ phiên phát. Cùng một thanh điều khiển xuất hiện ở đáy video và tự ẩn sau 2 giây không thao tác. Con trỏ trên vùng video tự ẩn sau 2 giây đứng yên ở cả cửa sổ thường và toàn màn hình. Di chuột để hiện lại. Biểu tượng thu nhỏ, **Esc** hoặc **F11** khôi phục cửa sổ. Chế độ này tự thoát khi chuyển sang MP3 hoặc khi danh sách dừng.
7. Khi đóng, MP34 lưu thư mục, tệp, playlist và vị trí gần nhất vào `%LOCALAPPDATA%\AmAnh\session.json`. Lần mở sau, ứng dụng nạp lại thư mục và hiển thị tệp đã lưu. Bấm **Phát** để tiếp tục từ vị trí đó. Nếu bài cuối đã phát hết, lần phát tiếp bắt đầu từ đầu bài.

Cửa sổ **Video nổi** nhận cùng vùng phát và thanh điều khiển thu gọn, giữ trạng thái và vị trí phát. Cửa sổ nổi có thể kéo và đổi kích thước, đồng thời vẫn hiện khi thu nhỏ cửa sổ chính. Đóng hoặc đưa video về sẽ gắn vùng phát lại vào cửa sổ chính. Nếu danh sách dừng hoặc chuyển sang MP3, cửa sổ nổi tự ẩn.

## Playlist riêng

1. Bấm **Playlist** trong khung bên trái để xem playlist đã lưu hoặc tạo playlist mới. Chọn một playlist để xem các bài và thao tác thêm, bỏ, sắp xếp, đổi tên hoặc xóa. Bấm **←** để quay về danh sách playlist. Xóa playlist có hộp xác nhận.
2. `PlaylistStore` đọc `%LOCALAPPDATA%\AmAnh\playlists.json` khi mở danh sách playlist lần đầu. Playlist lưu đường dẫn tuyệt đối theo thứ tự. Khi chỉnh sửa, ứng dụng ghi JSON vào tệp tạm rồi thay dữ liệu cũ và cập nhật giao diện sau khi lưu thành công. Khi dữ liệu cũ không đọc được, ứng dụng báo lỗi và giữ dữ liệu trên đĩa để người dùng khôi phục.
3. Khi chỉnh playlist đang phát, trình phát giữ bài hiện tại và cập nhật hàng đợi theo thứ tự mới. Nếu xóa playlist đang phát, bài hiện tại vẫn phát đến hết.

## Cắt và xuất

1. **Cắt và xuất** tìm hai công cụ trong thư mục con `ffmpeg`, thư mục ứng dụng, rồi `PATH`. Hộp thoại dùng tệp đang chọn hoặc đang phát làm nguồn ban đầu. Có thể chọn tệp khác.
2. `ffprobe` đọc thời lượng và luồng. Người dùng chọn cắt MP4, cắt MP3 hoặc tách MP3 từ MP4 tùy nguồn, nhập hai mốc hoặc lấy thời gian phát nếu trùng tệp. Hộp thoại hiển thị độ dài và báo mốc sai hoặc luồng còn thiếu.
3. Người dùng chọn đường dẫn đích và xác nhận nếu tệp đã tồn tại. `MediaExporter` kiểm tra lại nguồn, mốc và luồng, giữ nguồn mở ở chế độ đọc trong suốt tác vụ, rồi chạy FFmpeg không hiện cửa sổ. MP4 dùng H.264 và AAC nếu có âm thanh. MP3 dùng LAME.
4. FFmpeg ghi vào tệp tạm cùng thư mục đích và gửi tiến độ qua stdout. Sau khi tiến trình thành công và `ffprobe` đọc được đúng luồng đầu ra, app mới chuyển tệp tạm sang tên đích. Khi hủy, app dừng tiến trình và chờ dọn tệp tạm. Khi lỗi, app dọn tệp tạm và giữ tệp đích cũ.
