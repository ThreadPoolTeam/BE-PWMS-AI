# API

- Route bắt đầu bằng `/api/v1/`, danh từ số nhiều, kebab-case.
- Controller nhận request, gọi handler và trả kết quả. Không trả entity ra ngoài.
- Request có body hoặc form phải có FluentValidation validator. Đăng ký module bằng `AddModuleValidators`. Filter chung trong `BuildingBlocks` chạy validator trước handler. Validator kiểm hình thức, không đọc database. Handler kiểm quyền, trạng thái và ràng buộc dữ liệu trong transaction.
- Chuỗi nhập thông thường được cắt khoảng trắng ở biên. Giữ nguyên `password`, `currentPassword`, `newPassword` và `confirmPassword`.
- Quyền kiểm ở backend cho mọi endpoint. Khai báo endpoint công khai hoặc policy tương ứng. Cần kiểm phạm vi kho khi endpoint dùng dữ liệu kho.
- Người quản lý tài khoản chỉ thao tác được trên tài khoản và vai trò có quyền quản trị nằm trong quyền quản trị của mình. Quyền nghiệp vụ không bị giới hạn này, trừ khi tự gán vai trò cho chính mình. Quyền quản trị là danh sách `Access.AdministrativePermissions`; module thêm quyền quản trị mới phải bổ sung vào đó. Sửa quyền của vai trò vẫn cần có đủ mọi quyền liên quan.
- Mọi endpoint hiện trong Scalar với `ProducesResponseType` cho kết quả và lỗi. Không viết XML comment trên controller.

## Đăng nhập và bảo mật

- `__Host-pwms` là cookie truy cập HttpOnly, Secure, SameSite=Lax, Path=/, với hạn bằng nửa `sessionIdleMinutes` nhưng không quá 5 phút, để refresh token còn hiệu lực khi cookie này hết hạn. Quyền, trạng thái tài khoản và phiên được đọc lại từ database ở mỗi request. Cookie `__Secure-pwms-refresh` có SameSite=Strict và Path=/api/v1/auth.
- Request ghi có header `X-CSRF-TOKEN`. Lấy `{ requestToken }` từ `GET /api/v1/auth/antiforgery`. Lấy lại CSRF token sau đăng nhập, đăng xuất, refresh và khi cookie truy cập đã hết hạn trước khi gọi refresh.
- `POST /auth/refresh` xoay refresh token. Mã `REFRESH_ALREADY_ROTATED` chỉ áp dụng trong 10 giây cho token liền trước token hiện hành. Dùng lại token đã xoay ngoài trường hợp đó sẽ thu hồi phiên.
- `POST /auth/logout` trả 204 và xóa cả hai cookie kể cả khi không còn phiên, miễn là request có CSRF hợp lệ.
- Lấy người thực hiện từ phiên. Đăng nhập bằng email và mật khẩu. Email hoặc mật khẩu sai, tài khoản chưa đặt mật khẩu, bị khóa đăng nhập hoặc ngưng hoạt động cùng trả `INVALID_CREDENTIALS`.
- Khóa tạm khi đăng nhập áp dụng cho lần đăng nhập mới. Năm lần nhập sai mật khẩu hiện tại trong 15 phút khi tự đổi mật khẩu sẽ thu hồi phiên đã thực hiện thao tác.
- Không cấp mật khẩu tạm. Thư tạo tài khoản chứa liên kết `<LoginUrl>#activation=<token>`, dùng một lần trong 72 giờ. Người dùng đặt mật khẩu qua `POST /auth/reset-password`, đồng thời email được xác thực. Gửi lại thư thì liên kết cũ hết hiệu lực. Token nằm sau `#` nên không vào log của máy chủ hay proxy.
- Email bị quản trị viên đổi thì lần đăng nhập sau phải xác thực bằng OTP. Trước khi xác thực, phiên chỉ dùng được các endpoint có `AllowAccountSetup`, và email đó không nhận được OTP quên mật khẩu. Email cũ nếu đã xác thực thì nhận thư báo thay đổi, không kèm mã hay liên kết. `PUT /users/{id}` bắt buộc có `reason` khi đổi email, còn `PUT /users/{id}/roles` luôn bắt buộc. `reason` tối đa 500 ký tự và được ghi vào nhật ký.
- `GET /auth/password-policy` trả `{ minLength }` theo cấu hình đang dùng, không cần đăng nhập, để màn đặt mật khẩu hướng dẫn đúng. Các giá trị cấu hình khác chỉ người có quyền `CONFIG_MANAGE` đọc được.
- Mật khẩu không được chứa phần trước `@` của email khi phần này có từ 4 ký tự.
- Email cần tên miền đầy đủ, chỉ dùng ký tự ASCII và tối đa 254 ký tự. Số điện thoại không bắt buộc. Khi nhập phải có 10 hoặc 11 số bắt đầu bằng `0`, hoặc `+` kèm mã quốc gia với tổng 8 đến 15 số. Cho phép khoảng trắng, gạch nối và ngoặc tròn.
- `POST /auth/forgot-password` luôn trả 204 cho yêu cầu có JSON hợp lệ. Bước xác thực OTP cấp reset token dùng một lần trong 10 phút. OTP dùng 6 chữ số, hạn 10 phút, sai 5 lần thì mã bị hủy, tối đa một mã mỗi phút và 5 mã mỗi giờ cho từng mục đích. OTP dùng riêng theo mục đích. Khi gửi lại OTP xác thực email sớm hơn giới hạn, API trả `429 TOO_MANY_REQUESTS` kèm `Retry-After`. Tài khoản chưa đặt mật khẩu lần đầu không nhận OTP quên mật khẩu, quản trị viên gửi lại thư tạo tài khoản. Yêu cầu gửi OTP quên mật khẩu vẫn trả 204 khi vượt giới hạn.
- Tệp dùng `multipart/form-data` với trường `file`. Dung lượng tệp tối đa 2 MB. Giới hạn HTTP cho multipart là 10 MB. Import cho phép tối đa 500 người và 20 MB sau giải nén, với nhiều mã vai trò cách nhau bằng dấu `;`. `dryRun` mặc định là `true`.

## Mã trả về

| Trường hợp | Mã |
|---|---|
| Đọc, sửa hoặc xem trước thành công có dữ liệu | 200 |
| Tạo người dùng, nhân bản vai trò hoặc ghi lần import | 201 |
| Thao tác thành công không có dữ liệu trả về | 204 |
| JSON hỏng, sai kiểu hoặc thiếu dữ liệu tương ứng với kiểu request | 400 |
| Chưa đăng nhập, thiếu quyền | 401, 403 |
| Không tìm thấy dữ liệu hoặc route | 404 |
| Sai phương thức HTTP | 405 |
| Không có định dạng phản hồi phù hợp | 406 `NOT_ACCEPTABLE` |
| Yêu cầu quá thời gian chờ | 408 `REQUEST_TIMEOUT` |
| Phiên bản cũ, thông tin định danh trùng, xung đột nghiệp vụ, xung đột cập nhật EF Core hoặc giao dịch PostgreSQL bị xung đột | 409 |
| Tệp hoặc request vượt kích thước | 413 |
| Định dạng request hoặc tệp không được hỗ trợ | 415 |
| Dữ liệu không hợp lệ hoặc vượt giới hạn nghiệp vụ | 422 |
| Quá giới hạn tần suất, có `Retry-After` | 429 |
| Lỗi hệ thống | 500 |
| Phản hồi từ dịch vụ phụ thuộc không hợp lệ | 502 `BAD_GATEWAY` |
| Dịch vụ tạm thời không sẵn sàng, gồm mất kết nối hoặc hết thời gian chờ PostgreSQL | 503 `SERVICE_UNAVAILABLE` |
| Dịch vụ phụ thuộc quá thời gian chờ | 504 `GATEWAY_TIMEOUT` |

`Accept` chấp nhận JSON mặc định, wildcard và `application/problem+json`. Nếu yêu cầu kiểu phản hồi JSON không hỗ trợ, API trả `406 NOT_ACCEPTABLE` với `application/problem+json`. Các endpoint tải tệp dùng kiểu nội dung của tệp.

Lỗi theo RFC 9457, có `title`, `status`, `code`, `traceId` và `errors` là đối tượng ánh xạ tên trường sang danh sách câu tiếng Việt. Các hằng mã lỗi dùng chung nằm trong `BuildingBlocks`. Mỗi module khai báo mã nghiệp vụ của mình trong một tệp. FE xử lý theo `code` và tên trường. Từng đoạn của đường dẫn trường dùng camelCase, ví dụ `value.passwordMinLength`. Lỗi đọc JSON dùng tên trường hoặc `body`. Khi thông tin định danh bị trùng, `DUPLICATE_VALUE` chỉ ra các trường `userName`, `email` hoặc `employeeCode` bị trùng. Đổi và đặt lại mật khẩu báo lỗi theo `newPassword` và `confirmPassword`. Import thêm `rowErrors` với `row`, `column`, `code`, `message`.

Lỗi 5xx ghi kiểu exception, stack trace, SQLSTATE và tên constraint nếu PostgreSQL cung cấp. Log và phản hồi dùng cùng trace ID. Nội dung exception và dữ liệu đầu vào không được đưa vào log.

Đổi hoặc bỏ field, route, `code` đang dùng thì báo người làm frontend trước. Xem trạng thái lần import cần quyền `USER_MANAGE` và phải là người tạo lần import hoặc có thêm `ROLE_MANAGE`. Danh sách phân trang trả `{ items, totalCount, page, pageSize }`, với `pageSize` từ 1 đến 200. Mỗi API danh sách có record filter riêng nhận từ query: gộp nhiều điều kiện là phép và, lặp lại một điều kiện (`roleId=a&roleId=b`) là phép hoặc, bỏ trống là không lọc, `from` và `to` tính cả hai đầu, gửi kèm múi giờ. `sort` nhận tên một cột cho phép, thêm `-` phía trước để giảm dần; tên khác trả 422, bỏ trống là thứ tự mặc định. Tìm theo tên, bộ phận và lý do không phân biệt hoa thường và dấu tiếng Việt. Nhật ký tra cứu tối đa 366 ngày mỗi yêu cầu và xuất tối đa 10.000 dòng. Thống kê ngày dùng múi giờ Việt Nam.

## Thông tin tài khoản

Tạo, sửa, nhập Excel tài khoản và tạo quản trị viên đầu tiên dùng chung quy tắc trong `RequestRules`. Mỗi ô báo câu riêng cho để trống, quá dài và sai dạng.

| Trường | Quy tắc | Lưu |
|---|---|---|
| `fullName` | Bắt buộc, tối đa 150 ký tự. Chữ cái mọi ngôn ngữ, khoảng trắng và `' ’ - .`, mở đầu bằng chữ cái, ít nhất 2 chữ cái | Bỏ khoảng trắng thừa, dạng NFC |
| `department` | Bắt buộc, tối đa 100 ký tự. Chữ cái, số, khoảng trắng và `& - / . , ( )`, ít nhất 1 chữ cái | Bỏ khoảng trắng thừa, dạng NFC |
| `employeeCode` | Bắt buộc, tối đa 32 ký tự. Chữ không dấu, số và `. _ -`, mở đầu và kết thúc bằng chữ hoặc số. Mã vai trò dùng cùng quy tắc, tối đa 64 ký tự | Bỏ khoảng trắng đầu cuối |
| `email` | Bắt buộc, tối đa 254 ký tự | Bỏ khoảng trắng đầu cuối |
| `phoneNumber` | Không bắt buộc. Số di động hoặc cố định có thật theo dữ liệu libphonenumber. Không có mã nước thì hiểu là số Việt Nam. Chỉ nhận số, khoảng trắng, `- ( )` và `+` ở đầu, tối đa 32 ký tự | Dạng quốc tế E.164, ví dụ `+84905123456`. API trả về dạng này |

Thay đổi tài khoản hoặc vai trò bị từ chối với `409 LAST_ADMIN` nếu sau đó không còn người nào đang hoạt động, đã kích hoạt, đã xác nhận email và giữ vai trò `SYSTEM_ADMIN` đang bật. Vai trò tự tạo có đủ quyền không được tính.

## Cấu hình bảo mật

`PUT /security-settings` nhận `{ version, value, reason }`. `reason` bắt buộc, tối đa 500 ký tự. Khôi phục bản cũ tạo phiên bản mới. Chính sách mật khẩu áp dụng ở lần đổi/đặt tiếp theo. Cửa sổ khóa áp dụng ở lần đăng nhập tiếp theo. Hạn nhàn rỗi áp dụng ở lần tạo hoặc xoay refresh token tiếp theo. Hạn tuyệt đối được cố định khi tạo phiên.

| Trường của `value` | Mặc định | Khoảng |
|---|---:|---:|
| `passwordMinLength` | 10 | 10–128 ký tự |
| `passwordHistoryCount` | 3 | 3–12 mật khẩu gần nhất |
| `failedLoginLimit` | 5 | 1–5 lần |
| `failedLoginWindowMinutes` | 15 | 15–60 phút |
| `lockoutMinutes` | 15 | 15–60 phút |
| `sessionIdleMinutes` | 30 | 1–30 phút |
| `sessionMaxHours` | 12 | 1–12 giờ |
