# Database

PostgreSQL 18, **DB First**: file SQL trong repo quyết định cấu trúc bảng, code C# viết theo. EF Core 10 chỉ dùng để đọc ghi.

## Quy ước

- Mỗi module một schema và một `DbContext`. Module không tạo khóa ngoại sang schema của module khác.
- Tên bảng và cột `snake_case`. EF Core tự đổi tên C# sang kiểu này.
- Khóa chính `uuid`. Thời điểm lưu UTC bằng `timestamptz`. Enum lưu dạng chữ.
- Mapping đặt trong `Infrastructure/Configurations/`, không dùng attribute trong `Domain`.

## Đổi cấu trúc bảng

1. Tạo file `docs/database-schema/<schema>/<yyyymmddhhmm>_<tên>.sql`. Mỗi lần đổi một file mới, nên không conflict.
2. Chạy file đó trên database dev.
3. Sửa entity và mapping cho khớp. Viết tay, hoặc tham khảo kết quả `dotnet ef dbcontext scaffold`.
4. Commit SQL và code cùng nhau.

- File SQL đã lên `dev` thì không sửa. Sai thì tạo file mới. Ngoại lệ duy nhất: file làm CI lỗi nên chưa vào được `production` thì sửa bằng PR gắn nhãn `sql-fix`.
- Trước khi review, merge `dev` mới nhất vào nhánh của mình. File SQL dùng bảng của PR vừa merge thì tên phải có thời gian muộn hơn.
- Không viết `BEGIN;`, `COMMIT;`, `ROLLBACK;` trong file SQL. CI chạy tất cả file mới trong một transaction.
- Chạy tất cả file theo thứ tự tên trên database trống phải ra đúng cấu trúc hiện tại.
- Không dùng `dotnet ef migrations`, `MigrateAsync` hay `EnsureCreated`. API không tự đổi cấu trúc database.
- SQL xóa cột, xóa bảng hoặc làm mất dữ liệu phải được duyệt trước.

## Dữ liệu mẫu

- Dữ liệu hệ thống bắt buộc phải có, như vai trò và quyền, nằm trong `docs/database-schema/`.
- Dữ liệu mẫu để thử nằm trong `docs/database-seed/<schema>/<yyyymmddhhmm>_<tên>.sql`. CI nạp sau khi tạo bảng, test không dùng.
- Seed dùng khóa cố định và `ON CONFLICT DO NOTHING`. Không ghi mật khẩu, kể cả đã băm, hay thông tin người thật. Repo công khai.
- Dữ liệu nhập tay trên nhánh Neon của mình không tự sang `production`.

## Database khi dev

- Mặc định dùng PostgreSQL 18 trong Docker trên máy mình. Chỉ dùng Neon khi cần: thử chung với người khác, demo, hoặc kiểm tra file SQL trên Neon trước khi mở PR.
- Cả nhóm dùng chung giờ chạy miễn phí của Neon. Backend đang chạy thì Neon không tự ngủ, nên dùng xong phải tắt backend và đặt `ConnectionStrings:pwms` về Docker theo `README.md`.
- Trên Neon, mỗi người dùng nhánh riêng `dev-<tên>`. Không nối backend dev vào `production`.
- Chỉ CI được chạy file SQL trên `production`, sau khi PR merge vào `dev`. Cách hoạt động ở `README.md`.

## An toàn dữ liệu

- Không `DROP`, `TRUNCATE`, tạo lại hay sửa tay database có dữ liệu khi chưa được yêu cầu.
- Trước khi chạy SQL rủi ro trên dữ liệu thật: sao lưu và chạy thử trên bản sao.
- Test chạy trên PostgreSQL riêng, không dùng database dev, không dùng SQLite hay database trong bộ nhớ.
- Tài khoản chạy API chỉ có quyền đọc ghi dữ liệu. Tài khoản đổi cấu trúc bảng tách riêng khi triển khai.

## Đọc và ghi

- Truy vấn chỉ đọc dùng `AsNoTracking` và chỉ lấy cột cần dùng.
- Danh sách luôn phân trang ở database. Không gọi truy vấn trong vòng lặp.
- Dữ liệu nhiều người cùng sửa phải có kiểm tra phiên bản, trùng thì trả 409.
- SQL tự viết luôn dùng tham số, không nối chuỗi.

## Transaction

- Mọi `DbContext` trong một request dùng chung một kết nối. Ghi nhiều module thì bọc trong `IUnitOfWork.ExecuteAsync`.
- Không gọi HTTP, AI hay gửi mail trong transaction. Ghi sự kiện bằng `IOutbox` để gửi sau.
