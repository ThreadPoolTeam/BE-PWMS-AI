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

- File SQL đã lên `dev` thì không sửa. Sai thì tạo file mới.
- Chạy tất cả file theo thứ tự tên trên database trống phải ra đúng cấu trúc hiện tại.
- Không dùng `dotnet ef migrations`, `MigrateAsync` hay `EnsureCreated`. API không tự đổi cấu trúc database.
- SQL xóa cột, xóa bảng hoặc làm mất dữ liệu phải được duyệt trước.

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
