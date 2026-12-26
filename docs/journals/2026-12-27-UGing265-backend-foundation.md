# Dựng nền backend

- **Người làm:** UGing265
- **Module:** chung
- **PR:** chưa có

## Đã làm

- Dựng khung 10 module, mỗi module một project.
- Dựng API .NET 10: Scalar, health check, lỗi chuẩn, kết nối PostgreSQL. Aspire là tùy chọn khi dev.
- Viết `AGENTS.md` và `docs/systemmd/`, thêm skill dùng chung vào `.agents/skills/`.
- Thêm GitHub Actions: mỗi PR tự build và test.
- Chưa có: bảng, đăng nhập, nghiệp vụ của mọi module.

## Đã chốt

- Modular monolith, không microservices. DB First trên PostgreSQL 18, không dùng EF migration.
- Dùng ba nhánh `dev`, `staging`, `main`, chỉ vào bằng PR.
- SRS và SDS chỉ để tham khảo.
- Gộp `Approval` vào `Placement`, `Visualization` vào `Reporting`, bỏ `Workflows`. Còn 10 module.

## Còn lại

- Người lập phương án có được tự duyệt không? (SRS Q-10) Cần chốt trước khi làm chức năng duyệt.
- Có cổng cho khách hàng không? `scope.md` nói có, SRS nói không. Cần chốt trước khi làm phân quyền.
- Frontend gọi `localhost:5000`, backend chạy `7080` và `5080`. Sửa bên nào?
