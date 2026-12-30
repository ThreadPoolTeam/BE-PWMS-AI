# Sửa lỗi tìm kiếm bằng emoji

- **Người làm:** UGing265
- **Module:** Authentication
- **PR:** [#5](https://github.com/ThreadPoolTeam/BE-PWMS-AI/pull/5)

## Đã làm

- Tìm bằng emoji ở tài khoản, vai trò và lịch sử cấu hình không còn lỗi 500. Trước đó `SearchPattern` cắt đôi ký tự emoji.

## Đã chốt

- Chỉ chữ tiếng Việt được bỏ dấu khi tìm. Chữ Nhật, Hàn và các chữ khác giữ nguyên, vì bỏ dấu có thể thành chữ khác.

## Còn lại

- Chữ nước ngoài có dấu lạ, như `Ünal`, tìm chưa ra.
