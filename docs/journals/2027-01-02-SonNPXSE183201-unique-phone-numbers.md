# Không cho trùng số điện thoại

- **Người làm:** SonNPXSE183201
- **Module:** Authentication
- **PR:** #10

## Đã làm

- Một số điện thoại chỉ dùng cho một tài khoản, kể cả tài khoản đã ngưng. Áp dụng khi tự sửa hồ sơ, tạo, sửa và nhập từ Excel.
- Trùng thì trả `409 DUPLICATE_VALUE` ở trường `phoneNumber`. Nhập từ Excel thì báo ở từng dòng.

## Đã chốt

- Không phân biệt số di động và số cố định.
- Không thêm unique index, vì database đang có thể có số trùng và file SQL sẽ lỗi khi merge. Khóa theo số trong transaction để hai người lưu cùng lúc thì chỉ một người được.
- Tài khoản đã trùng số từ trước vẫn sửa được thông tin khác, chỉ kiểm tra khi đổi số.
