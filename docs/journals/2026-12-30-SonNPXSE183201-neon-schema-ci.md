# CI cập nhật schema Neon

- **Người làm:** SonNPXSE183201
- **Module:** Không thuộc module nào
- **PR:** chưa mở

## Đã làm

- Merge vào `dev` thì CI chạy các file SQL mới lên nhánh Neon `production`, trong một transaction.
- PR vào `dev` bị báo lỗi nếu sửa hoặc xóa file SQL đã merge. Toàn bộ file SQL và dữ liệu mẫu được chạy thử trên database trống.
- Thêm thư mục `docs/database-seed/` cho dữ liệu mẫu và quy tắc dùng Docker hằng ngày, Neon khi cần.

## Đã chốt

- Dùng script `psql`, chưa thêm thư viện migration, vì repo chỉ cần chạy file SQL theo thứ tự.
- SQL có thể mất dữ liệu phải chờ người duyệt, phần còn lại tự chạy.

## Còn lại

- Trước khi merge, người có quyền Admin làm phần cài đặt trong `README.md`.
