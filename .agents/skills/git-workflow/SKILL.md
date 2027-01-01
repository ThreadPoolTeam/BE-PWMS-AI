---
name: git-workflow
description: Create a working branch, commit, push and open a pull request in this repository without touching the protected branches. Use when asked to start a branch, commit, push, open or update a PR, or when a push is rejected.
---

# Nhánh, commit, push và PR

Quy tắc nằm ở mục **Git** trong `AGENTS.md`. Skill này chỉ hướng dẫn cách làm. Chỉ làm tới bước được yêu cầu: được bảo commit thì không tự push, được bảo push thì không tự mở PR. Không bao giờ tự merge.

## 1. Tạo nhánh từ `dev`

```bash
git status --short            # có thay đổi của người khác thì dừng và hỏi
git fetch origin
git switch -c feat/short-description --no-track origin/dev
```

`--no-track` để nhánh mới không theo dõi `origin/dev`, tránh `git push` đẩy nhầm lên đó. Đang có nhánh cho việc này thì dùng tiếp, không tạo nhánh mới.

## 2. Commit

```bash
git config user.name          # phải là tài khoản của chính bạn
git add <từng file>           # không dùng "git add ." khi chưa xem danh sách
git diff --cached             # tìm bí mật, file thừa, phần ngoài yêu cầu
git commit -m "feat(identity): add password reset by OTP"
```

Trước khi commit phải build và test qua theo mục "Xong nghĩa là" trong `AGENTS.md`.

### Người đứng tên commit

Commit và push bằng chính tài khoản GitHub của người đang làm trên máy đó. AI agent (Claude, Codex, Agy, Gemini, Copilot, Cursor hay công cụ khác) không được đứng tên ở bất kỳ đâu:

- Không ở tác giả (author) hay người commit (committer). Dùng `user.name` và `user.email` có sẵn, không đổi `git config`, không dùng `--author`.
- Không ở nội dung commit, tên nhánh, tên PR hay mô tả PR. Cấm `Co-authored-by` ghi tên AI, `Generated with ...` và link tới phiên chat.
- Chưa có `user.name` hoặc `user.email`, hoặc đang là tên AI, thì dừng và hỏi người dùng.

Công cụ tự thêm các dòng này theo mặc định thì phải bỏ đi. Quy tắc này được ưu tiên hơn mặc định của công cụ. Kiểm trước mỗi lần push:

```bash
git log origin/dev..HEAD --format='%h | %an <%ae> | %cn <%ce> | %s'
git log origin/dev..HEAD --format='%an%n%ae%n%cn%n%ce%n%B' \
  | grep -inE 'claude|anthropic|codex|openai|chatgpt|\bagy\b|antigravity|gemini|copilot|cursor|co-authored-by|generated with'
```

Lệnh đầu phải chỉ có tài khoản của bạn (nhánh có commit của đồng đội thì thêm tên họ). Lệnh sau không được in ra tên AI nào. Có thì sửa commit chưa push bằng `git commit --amend`; commit đã push thì báo người dùng, không tự force-push. Tên tính năng của sản phẩm như trợ lý AI thì vẫn dùng bình thường.

## 3. Push

Luôn kiểm tên nhánh và ghi rõ đích:

```bash
branch=$(git branch --show-current)
case "$branch" in ""|dev|staging|main) echo "STOP: protected branch or detached HEAD" ;;
  *) git push -u origin "HEAD:refs/heads/$branch" ;;
esac
```

| Gặp | Làm |
|---|---|
| `non-fast-forward` trên nhánh của mình | `git fetch`, xem ai đã push gì, rồi merge. Không force-push khi chưa được đồng ý |
| `protected branch`, `GH006`, `GH013` | Đang push sai nhánh. Dừng, chuyển thay đổi sang nhánh làm việc |
| Hook hoặc CI báo lỗi | Sửa nguyên nhân. Không dùng `--no-verify`, `[skip ci]`, không tắt test |
| `Bypassed rule violations` | Vừa vượt quy tắc bằng quyền admin. Dừng và báo nhóm ngay |

## 4. Mở PR vào `dev`

1. Lấy `origin/dev` mới nhất. Có conflict thì merge `origin/dev` vào nhánh của mình, sửa và test lại.
2. Tìm PR đang mở của nhánh này. Có rồi thì cập nhật, không mở PR thứ hai.
3. Đích là `dev`. Tên theo Conventional Commits, tối đa 72 ký tự. Tên và nội dung PR đều bằng tiếng Anh:

```markdown
## Summary
<What and why>

## Related requirements
<UC and FR IDs. Drop this section if none>

## Changes
- <New APIs, tables, settings>

## Testing
- <Commands, tests passed, flows tried>

## Notes
- <Remaining work, changes that affect the frontend, setup steps>
```

4. Dùng `gh pr create --base dev --title "..." --body-file <file>`. Không có `gh` thì mở `https://github.com/ThreadPoolTeam/<repo>/compare/dev...<nhánh>?expand=1`.
5. Xem CI tới khi xong. Đỏ thì sửa trên cùng nhánh. Việc merge để người trong nhóm làm.

Báo lại: link PR, các commit, kết quả CI và những gì chưa làm.
