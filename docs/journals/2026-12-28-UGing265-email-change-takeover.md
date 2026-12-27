# Chặn chiếm tài khoản qua đổi email

- **Người làm:** UGing265
- **Module:** Authentication
- **PR:** #1

## Đã làm

- Email chưa xác thực không nhận và không dùng được OTP quên mật khẩu. Trước đó quản trị viên đổi email của người khác rồi tự đặt lại mật khẩu được.
- Email cũ đã xác thực nhận thư báo khi bị đổi. Thư không kèm mã hay liên kết.
- Bắt buộc nhập `reason` khi đổi email và khi gán vai trò, lưu vào nhật ký.

## Đã chốt

- Không gửi OTP về email cũ, vì email cũ có thể đã mất hoặc bị gõ nhầm. Chủ tài khoản đăng nhập bằng mật khẩu cũ rồi xác thực email mới.
- `PUT /users/{id}/roles` thiếu `reason` thì bị từ chối. Frontend cần thêm trường này.

## Còn lại

- Người vừa quên mật khẩu vừa mất email cũ chưa có cách khôi phục trong phần mềm. Đề xuất cần quản trị viên thứ hai xác nhận, nhóm chưa chốt.
- Tài khoản chưa kích hoạt vẫn nhận liên kết đặt mật khẩu ở email do quản trị viên nhập, vì chưa có mật khẩu nào để đối chiếu.
